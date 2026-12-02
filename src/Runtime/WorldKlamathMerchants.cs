using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>A box's restock rows in the script ledger (KLA-001 4b): units the box's own map_enter_p_proc created in it.</summary>
public sealed record SavedBoxStock([property: System.Text.Json.Serialization.JsonRequired] int Map, [property: System.Text.Json.Serialization.JsonRequired] string Box,
    [property: System.Text.Json.Serialization.JsonRequired] int Pid, [property: System.Text.Json.Serialization.JsonRequired] int Quantity);

/// <summary>A Klamath merchant's own good that its box's restock destroyed (KLA-001), by area.</summary>
public sealed record SavedDestroyedGoods([property: System.Text.Json.Serialization.JsonRequired] int Map,
    [property: System.Text.Json.Serialization.JsonRequired] ConsumedItem[] Rows);

public sealed record SavedMerchant([property: System.Text.Json.Serialization.JsonRequired] int Map,
    [property: System.Text.Json.Serialization.JsonRequired] string Npc);

public sealed partial class WorldSession
{
    /// <summary>The verified box (KlamathMerchants) of a Klamath merchant whose audited talk swaps its goods with it; null otherwise.</summary>
    internal MapObject? MerchantBox(MapDocument map, MapObject npc)
    {
        if (ScriptProfile() is not { } profile || map.ScriptBindings.FirstOrDefault(b => b.Sid == npc.Header.Sid) is not { } binding
            || profile.Program(binding.Program.Path) is null || !KlamathMerchants.MerchantBoxes.TryGetValue(binding.Program.Path, out string? variable))
            return null;
        return KlamathMerchants.Box(map, variable) is { } box && RestockOf(map, box) != null ? box : null;
    }

    /// <summary>The box's verified restock (KlamathBoxRestock on its pinned RPU script); null for any other copy.</summary>
    private BoxRestockScript? RestockOf(MapDocument map, MapObject box) =>
        map.ScriptBindings.FirstOrDefault(b => b.Sid == box.Header.Sid) is { } binding && ScriptProfile()?.BoxRestock(binding.Program.Path) is { } script
            && binding.Program.Sha256 == KlamathBoxRestock.RpuPrograms.GetValueOrDefault(binding.Program.Path).Sha256 ? script : null;

    /// <summary>
    /// The boxes' map_enter_p_proc on the map just entered (CE runs it on every map load): the first entry sets LVAR 3 = 1,
    /// LVAR 0 = 0, LVAR 1 = 1; when LVAR 7 &lt; game_time one restock pass runs and LVAR 7 = game_time + the script's period.
    /// The box lock (LVAR 0) never meets the player: the three boxes stand outside the playable area (no hex of the town
    /// reaches them, even with every door open), so their goods leave only through barter or the merchant's corpse.
    /// The surplus leaves whatever units of the PID the box holds (CE stacks identical items, so which ones is invisible):
    /// the restock's own first, then goods the player sold there, then the merchant's own goods a talk moved there. A box
    /// whose merchant died is skipped: its goods are in the corpse (destroy_p_proc), which the restock does not touch.
    /// </summary>
    private void RunKlamathRestock()
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(CurrentMap) || ScriptProfile() == null) return;
        var map = Current.Map;
        foreach (string variable in KlamathMerchants.BoxPrograms.Keys)
        {
            if (KlamathMerchants.Box(map, variable) is not { } box || RestockOf(map, box) is not { } script || Current.Items.IsDeadMerchantBox(box.Key)
                || LocalBlock(CurrentMap, box.Header.Sid)?.ToArray() is not { Length: > KlamathBoxRestock.NextRestockLocal } locals) continue;
            if (locals[KlamathBoxRestock.FirstEntryLocal] == 0) { locals[KlamathBoxRestock.FirstEntryLocal] = 1; locals[KlamathBoxRestock.LockLocal] = 0; locals[1] = 1; }
            int now = (int)Math.Min(int.MaxValue, GameTime);
            if (locals[KlamathBoxRestock.NextRestockLocal] < now)
            {
                // Every PID the pass may create needs its PRO (the session's runtime prototypes): without them the box waits.
                var protos = script.Items.Select(i => ItemPrototype(CurrentMap, i.Pid)).ToArray();
                if (protos.Any(p => p is not { Type: 0 })) continue;
                var held = ContainerContents(box.Key).GroupBy(i => i.Source.Header.Pid).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
                foreach (var (pid, change) in KlamathBoxRestock.Pass(script, held, ScriptRandom))
                {
                    var proto = protos.First(p => p!.Pid == pid)!;
                    var source = CreatedItem(CurrentMap, box, proto);
                    if (change > 0) Current.Items.AddBoxStock(box.Key, source, proto, change);
                    else DestroySurplus(box, source, pid, -change);
                }
                locals[KlamathBoxRestock.NextRestockLocal] = (int)Math.Min(int.MaxValue, (long)now + script.PeriodTicks);
            }
            _scriptLocals[(CurrentMap, box.Header.Sid)] = locals;
        }
        TempleRevision++;
    }

    /// <summary>
    /// Removes <paramref name="surplus"/> units of <paramref name="pid"/> from the box: its restock units, then units the player
    /// sold there (a stored row leaves the ledger as taken by the script, so neither the box nor the dude keeps it), then
    /// the merchant's own goods (Sajag's PIDs 29 and 299 are on kisbox's list).
    /// </summary>
    private void DestroySurplus(MapObject box, MapObject stock, int pid, int surplus)
    {
        int own = Math.Min(surplus, Current.Items.BoxStockQuantity(stock.Key));
        if (own > 0) Current.Items.TakeBoxStock(stock.Key, own);
        surplus -= own;
        foreach (var area in Areas.OrderBy(a => a.Map.Prefix.Header.MapIndex))
            foreach (var row in area.Items.Stored.Where(s => s.DestinationMap == CurrentMap && s.DestinationOwnerKey == box.Key
                         && area.Items.Source(s.OwnerKey, s.ItemKey)?.Header.Pid == pid).ToArray())
            {
                if (surplus == 0) return;
                int units = Math.Min(surplus, row.Quantity);
                area.Items.Retrieve(row, units);
                if (!area.Items.TakeForScript(row.ItemKey, units)) throw new InvalidDataException("The restock could not destroy a unit sold to the box.");
                surplus -= units;
            }
        foreach (var (npc, item, remaining) in Current.Items.MovedGoods(box.Key).Where(g => g.Item.Header.Pid == pid))
        {
            if (surplus == 0) return;
            int units = Math.Min(surplus, remaining);
            Current.Items.DestroyMovedGoods(npc, item.Key, units);
            surplus -= units;
        }
        if (surplus != 0) throw new InvalidDataException("The restock surplus exceeds what the box holds.");
    }

    /// <summary>Goods sold to a Klamath merchant go to its verified box (the talk returns them there); a save keeps them.</summary>
    private bool KlamathBoxDestination(int map, string owner) => _enteredMaps.Contains(map) && _areas.TryGetValue(map, out var area)
        && area.Map.AllObjects.FirstOrDefault(o => o.Key == owner && o.Header.Pid >> 24 == 0) is { } box && RestockOf(area.Map, box) != null;

    /// <summary>Each verified Klamath merchant of a new area ledger: its box, and its body for the loot its box gives it.</summary>
    private void InstallKlamathMerchants(MapDocument map, ItemTransferSession items)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map.Prefix.Header.MapIndex) || ScriptProfile() == null) return;
        var merchants = map.AllObjects.Where(o => KlamathCombatant(map, o) != null).ToArray();
        var boxes = merchants
            .Select(npc => (Npc: npc, Box: MerchantBox(map, npc))).Where(p => p.Box != null).ToDictionary(p => p.Npc.Key, p => p.Box!.Key);
        items.MerchantBoxOf = key => boxes.GetValueOrDefault(key);
        foreach (var npc in merchants) items.RegisterMerchantBody(npc);
    }

    /// <summary>Provisioning from the verified combat_p_proc at the start of an actual NPC turn (CE fixed_param 4).</summary>
    private void RunKlamathCombatTurn(CombatantState actor)
    {
        RunSmileyCombatTurn(actor);
        const int duntonArmedLocal = 11;
        if (actor.DudeParty || Current.Map.AllObjects.FirstOrDefault(o => o.Key == actor.Id) is not { } npc
            || KlamathCombatant(CurrentMap, npc) is not { Rule: { WeaponPid: > 0 } rule }
            || ItemPrototype(CurrentMap, rule.WeaponPid) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype) return;
        bool dunton = rule.HostilityGlobal >= 0;
        var held = ContainerContents(npc.Key).FirstOrDefault(c => c.Quantity > 0 && c.Source.Header.Pid == rule.WeaponPid);
        if (held == null)
        {
            int[]? locals = dunton ? LocalBlock(CurrentMap, npc.Header.Sid)?.ToArray() : null;
            if (dunton && (locals == null || locals.Length <= duntonArmedLocal || locals[duntonArmedLocal] != 0)) return;
            Current.Items.AddMerchantWeapon(npc, CreatedItem(CurrentMap, npc, prototype), prototype);
            if (locals != null)
            {
                locals[duntonArmedLocal] = 1;
                _scriptLocals[(CurrentMap, npc.Header.Sid)] = locals;
            }
            TempleRevision++;
        }
        if (actor.Weapon.Pid == prototype.Pid) return;
        // CE's combat AI can ready the new item. Our AI starts with the script-provisioned melee weapon.
        var data = WeaponPrototypeData.Read(prototype);
        actor.Weapon = CombatWeapon.Primary($"PID {data.Pid}", data);
        actor.SecondMode = CombatWeapon.Secondary($"PID {data.Pid}", data);
    }

    private void MoveKlamathInventoryToBox(WorldArea area, MapObject npc)
    {
        if (MerchantBox(area.Map, npc) is not { } box || area.Items.IsDeadMerchantBox(box.Key)) return;
        int map = area.Map.Prefix.Header.MapIndex;
        foreach (var (owner, pid, count) in area.Items.CaptureBoxStock(merchantWeapons: true).Where(s => s.Owner == npc.Key))
        {
            var prototype = ItemPrototype(map, pid)!;
            area.Items.TakeBoxStock(CreatedKey(map, npc, pid), count);
            area.Items.AddBoxStock(box.Key, CreatedItem(map, box, prototype), prototype, count);
        }
        area.Items.MoveInventoryToBox(npc.Key);
    }

    private ItemTakeStatus CanTakeMerchantGoods(string owner, string key, int quantity, bool moving)
    {
        if (_activeFight != null) return ItemTakeStatus.Busy;
        var navigation = Current.Doors.Navigation(Location.Elevation);
        var status = Current.Items.CorpseMovedGood(owner, key) is { } moved
            ? quantity <= 0 || quantity > moved.Remaining ? ItemTakeStatus.InvalidQuantity : Current.Items.AccessContainer(owner, Location, navigation, moving)
            : Current.Items.CanTakeCorpseStock(owner, key, quantity, Location, navigation, moving);
        if (status != ItemTakeStatus.Ready) return status;
        var source = Current.Items.Contents(owner).Single(i => i.Source.Key == key).Source;
        long? unit = UnitWeight(CurrentMap, source), carried = CarriedWeight;
        if (!unit.HasValue || !carried.HasValue) return ItemTakeStatus.WeightUnavailable;
        return carried.Value > CarryCapacity || unit.Value * quantity > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }

    private bool IsMerchantCorpseGood(string owner, string key) => Current.Items.CorpseStockOwner(owner, key) != null
        || Current.Items.CorpseMovedGood(owner, key) != null;

    private void TakeMerchantGoods(string owner, string key, int quantity)
    {
        if (Current.Items.CorpseMovedGood(owner, key) is { } moved)
            Current.Items.GrantScriptItem(moved.Npc, moved.Item, InventoryPrototype(CurrentMap, moved.Item)!, quantity);
        else Current.Items.TakeCorpseStock(owner, key, quantity);
        TempleRevision++;
    }
    private ItemTakeStatus CanTakeAllFromMerchant(string owner, bool moving)
    {
        var lines = ContainerContents(owner).Where(l => l.Quantity > 0).ToArray();
        if (lines.Length == 0) return ItemTakeStatus.Empty;
        foreach (var line in lines) { var status = CanTakeItem(owner, line.Key, line.Quantity, moving); if (status != ItemTakeStatus.Ready && status != ItemTakeStatus.OverCapacity) return status; }
        long? carried = CarriedWeight, extra = CarryWeight.Total(lines.Select(l => (UnitWeight(l.SourceMap ?? CurrentMap, l.Source), l.Quantity)));
        if (!carried.HasValue || !extra.HasValue) return ItemTakeStatus.WeightUnavailable;
        return extra.Value > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }
    private ItemTakeStatus TakeAllFromMerchant(string owner, bool moving)
    {
        var status = CanTakeAllFromMerchant(owner, moving);
        if (status != ItemTakeStatus.Ready) return status;
        foreach (var line in ContainerContents(owner).Where(l => l.Quantity > 0).ToArray())
            if ((status = TakeItem(owner, line.Key, line.Quantity, moving)) != ItemTakeStatus.Ready) return status;
        return ItemTakeStatus.Ready;
    }

    private string[] CaptureMovedInventories() => Areas.SelectMany(a => a.Items.CaptureMovedInventories().Select(k => $"{a.Map.Prefix.Header.MapIndex}:{k}")).ToArray();
    private void RestoreMovedInventories(string[]? rows)
    {
        foreach (string row in rows ?? Array.Empty<string>())
        {
            int colon = row?.IndexOf(':') ?? -1;
            if (colon <= 0 || !int.TryParse(row![..colon], out int map) || !_areas.TryGetValue(map, out var area))
                throw new InvalidDataException("Checkpoint moved inventory names no area.");
            area.Items.MoveInventoryToBox(row[(colon + 1)..]);
        }
    }

    private SavedDestroyedGoods[] CaptureDestroyedGoods() => Areas.Select(a => new SavedDestroyedGoods(a.Map.Prefix.Header.MapIndex, a.Items.CaptureDestroyedGoods()))
        .Where(d => d.Rows.Length > 0).ToArray();
    private void RestoreDestroyedGoods(SavedDestroyedGoods[]? rows)
    {
        foreach (var row in rows ?? Array.Empty<SavedDestroyedGoods>())
        {
            if (row?.Rows == null || !_areas.TryGetValue(row.Map, out var area)) throw new InvalidDataException("Checkpoint destroyed goods name no area.");
            area.Items.RestoreDestroyedGoods(row.Rows);
        }
    }

    private SavedBoxStock[] CaptureBoxStock() => Areas.SelectMany(a => a.Items.CaptureBoxStock()
        .Select(s => new SavedBoxStock(a.Map.Prefix.Header.MapIndex, s.Owner, s.Pid, s.Quantity))).ToArray();

    private SavedMerchant[] CaptureMerchantWeapons() => Areas.SelectMany(a => a.Items.CaptureBoxStock(merchantWeapons: true)
        .Select(s => new SavedMerchant(a.Map.Prefix.Header.MapIndex, s.Owner))).ToArray();

    private SavedMerchant[] CaptureMerchantBoxRecipients() => Areas.SelectMany(a => a.Items.CaptureMerchantBoxRecipients()
        .Select(npc => new SavedMerchant(a.Map.Prefix.Header.MapIndex, npc))).ToArray();

    private void RestoreMerchantCombat(SavedScriptWorld? saved)
    {
        foreach (var row in saved?.MerchantWeapons ?? Array.Empty<SavedMerchant>())
        {
            if (row?.Npc == null || !_enteredMaps.Contains(row.Map) || !_areas.TryGetValue(row.Map, out var area)
                || area.Map.AllObjects.FirstOrDefault(o => o.Key == row.Npc) is not { } npc
                || KlamathCombatant(row.Map, npc) is not { Rule: { WeaponPid: > 0 } rule }
                || ItemPrototype(row.Map, rule.WeaponPid) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype } proto)
                throw new InvalidDataException("Checkpoint combat weapon names an unverified Klamath merchant.");
            area.Items.AddMerchantWeapon(npc, CreatedItem(row.Map, npc, proto), proto);
        }
        foreach (var row in saved?.MerchantBoxRecipients ?? Array.Empty<SavedMerchant>())
        {
            if (row?.Npc == null || !_areas.TryGetValue(row.Map, out var area))
                throw new InvalidDataException("Checkpoint merchant box recipient names no area.");
            area.Items.RestoreMerchantBoxRecipient(row.Npc);
        }
        foreach (var dead in Defeated)
            if (_areas[dead.Map] is { } area && area.Items.MerchantBoxOf?.Invoke(dead.Key) is { } box && !area.Items.IsDeadMerchantBox(box))
                throw new InvalidDataException("Checkpoint merchant box has no recipient.");
    }

    private void RestoreBoxStock(SavedBoxStock[]? rows)
    {
        foreach (var row in rows ?? Array.Empty<SavedBoxStock>())
        {
            if (row?.Box == null || row.Quantity <= 0 || !_areas.TryGetValue(row.Map, out var area)
                || area.Map.AllObjects.FirstOrDefault(o => o.Key == row.Box && o.Header.Pid >> 24 == 0) is not { } box
                || RestockOf(area.Map, box) is not { } script || !(script.Items.Any(i => i.Pid == row.Pid)
                    || area.Map.AllObjects.Any(npc => area.Items.MerchantBoxOf?.Invoke(npc.Key) == box.Key
                        && KlamathCombatant(row.Map, npc)?.Rule.WeaponPid == row.Pid))
                || ItemPrototype(row.Map, row.Pid) is not { Type: 0 } proto)
                throw new InvalidDataException("Checkpoint box stock names an unverified box or PID.");
            area.Items.AddBoxStock(box.Key, CreatedItem(row.Map, box, proto), proto, row.Quantity);
        }
    }
}
