using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>A box's restock rows in the script ledger (KLA-001 4b): units the box's own map_enter_p_proc created in it.</summary>
public sealed record SavedBoxStock([property: System.Text.Json.Serialization.JsonRequired] int Map, [property: System.Text.Json.Serialization.JsonRequired] string Box,
    [property: System.Text.Json.Serialization.JsonRequired] int Pid, [property: System.Text.Json.Serialization.JsonRequired] int Quantity);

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
    /// The box lock (LVAR 0) is not modelled: these boxes are only reached through their merchant's barter.
    /// </summary>
    private void RunKlamathRestock()
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(CurrentMap) || ScriptProfile() == null) return;
        var map = Current.Map;
        foreach (string variable in KlamathMerchants.BoxPrograms.Keys)
        {
            if (KlamathMerchants.Box(map, variable) is not { } box || RestockOf(map, box) is not { } script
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
                    // The surplus leaves the box's own restock units; goods the player sold there stay (not destroyed here).
                    else Current.Items.TakeBoxStock(source.Key, Math.Min(-change, Current.Items.BoxStockQuantity(source.Key)));
                }
                locals[KlamathBoxRestock.NextRestockLocal] = (int)Math.Min(int.MaxValue, (long)now + script.PeriodTicks);
            }
            _scriptLocals[(CurrentMap, box.Header.Sid)] = locals;
        }
        TempleRevision++;
    }

    /// <summary>Goods sold to a Klamath merchant go to its verified box (the talk returns them there); a save keeps them.</summary>
    private bool KlamathBoxDestination(int map, string owner) => _enteredMaps.Contains(map) && _areas.TryGetValue(map, out var area)
        && area.Map.AllObjects.FirstOrDefault(o => o.Key == owner && o.Header.Pid >> 24 == 0) is { } box && RestockOf(area.Map, box) != null;

    /// <summary>Each verified Klamath merchant of a new area ledger: its box, and its body for the loot its box gives it.</summary>
    private void InstallKlamathMerchants(MapDocument map, ItemTransferSession items)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map.Prefix.Header.MapIndex) || ScriptProfile() == null) return;
        var boxes = map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && o.Header.Sid != -1)
            .Select(npc => (Npc: npc, Box: MerchantBox(map, npc))).Where(p => p.Box != null).ToDictionary(p => p.Npc.Key, p => p.Box!.Key);
        if (boxes.Count == 0) return;
        items.MerchantBoxOf = key => boxes.GetValueOrDefault(key);
        foreach (var npc in map.AllObjects.Where(o => boxes.ContainsKey(o.Key))) items.RegisterMerchantBody(npc);
    }

    /// <summary>Debug/audit: the critter dies where it stands, as WorldDebug's kill does for hostiles (no XP, no scripts).</summary>
    internal void DebugDefeat(string key)
    {
        var critter = Current.Map.AllObjects.First(o => o.Key == key && o.Header.Pid >> 24 == 1);
        var placed = EffectiveObject(CurrentMap, critter);
        _defeated[(CurrentMap, key)] = new DefeatedCritter(CurrentMap, key, placed.Header.Pid, placed.Header.Elevation, placed.Header.Tile);
        TempleRevision++;
    }

    private ItemTakeStatus CanTakeCorpseStock(string owner, string key, int quantity, bool moving)
    {
        if (_activeFight != null) return ItemTakeStatus.Busy;
        var status = Current.Items.CanTakeCorpseStock(owner, key, quantity, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (status != ItemTakeStatus.Ready) return status;
        var source = Current.Items.Contents(owner).Single(i => i.Source.Key == key).Source;
        long? unit = UnitWeight(CurrentMap, source), carried = CarriedWeight;
        if (!unit.HasValue || !carried.HasValue) return ItemTakeStatus.WeightUnavailable;
        return carried.Value + unit.Value * quantity > CarryCapacity ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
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

    private SavedBoxStock[] CaptureBoxStock() => Areas.SelectMany(a => a.Items.CaptureBoxStock()
        .Select(s => new SavedBoxStock(a.Map.Prefix.Header.MapIndex, s.Owner, s.Pid, s.Quantity))).ToArray();

    private void RestoreBoxStock(SavedBoxStock[]? rows)
    {
        foreach (var row in rows ?? Array.Empty<SavedBoxStock>())
        {
            if (row?.Box == null || row.Quantity <= 0 || !_areas.TryGetValue(row.Map, out var area)
                || area.Map.AllObjects.FirstOrDefault(o => o.Key == row.Box && o.Header.Pid >> 24 == 0) is not { } box
                || RestockOf(area.Map, box) is not { } script || !script.Items.Any(i => i.Pid == row.Pid)
                || ItemPrototype(row.Map, row.Pid) is not { Type: 0 } proto)
                throw new InvalidDataException("Checkpoint box stock names an unverified box or PID.");
            area.Items.AddBoxStock(box.Key, CreatedItem(row.Map, box, proto), proto, row.Quantity);
        }
    }
}
