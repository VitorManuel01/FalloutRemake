using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// The new game's starting inventory, as the original gives it. A new game opens artemple.map (map 126, the Temple's
/// facade; the only map name the CE executable holds), whose artemple.int map_enter_p_proc runs Initial_Inven when
/// metarule(14, 0) (the map's first run); Initial_Inven does
///     item := create_object_sid(PID_SPEAR (7), 0, 0, -1); add_mult_objs_to_inven(dude_obj, item, 1);
/// so every character (premade or created) starts with one spear carried, not wielded. This project's new game opens
/// the Temple caves (arcaves.map, map 3, map script arcaves.int) directly, so the kit is given there at the new game.
/// The spear has no MAP record: it comes from a starting kit, a source with no place on the map (never listed as a
/// container, never reachable to take or return to), and is collected like any item, so throwing it, dropping it in the
/// challenge chest, wielding it and the checkpoint all follow the ordinary item routes (a TakenItem row of the kit).
/// </summary>
public sealed partial class ItemTransferSession
{
    private readonly HashSet<string> _startingKits = new(StringComparer.Ordinal);
    public bool IsStartingKit(string ownerKey) => _startingKits.Contains(ownerKey);

    internal void InstallStartingKit(MapObject kit)
    {
        if (_owners.ContainsKey(kit.Key) || kit.Offset != -1 || kit.Inventory.Length == 0
            || kit.Inventory.Any(e => e.Quantity <= 0 || e.Object.Offset != -1 || _owners.Values.Any(o => o.Inventory.Any(i => i.Object.Key == e.Object.Key))))
            throw new InvalidDataException("Starting inventory source is invalid or already installed.");
        _owners.Add(kit.Key, kit);
        _startingKits.Add(kit.Key);
    }

    /// <summary>Every unit of the kit not collected yet goes to the actor: a new game, or a save made before the kit.</summary>
    internal bool TakeStartingKit(string kitKey)
    {
        if (!_startingKits.Contains(kitKey)) return false;
        bool changed = false;
        foreach (InventoryEntry entry in _owners[kitKey].Inventory)
            if (!_taken.ContainsKey(entry.Object.Key)) { _taken.Add(entry.Object.Key, new(kitKey, entry.Object.Key, entry.Quantity)); changed = true; }
        if (changed) Revision++;
        return changed;
    }
}

public sealed partial class WorldSession
{
    // TempleMapScriptIndex: arcaves.map's header script (scripts.lst line 25 = arcaves.int).
    // ArTempleMapScriptIndex: artemple.map's header script (scripts.lst line 745 = artemple.int, original Initial_Inven host).
    public const int StartingSpearPid = 7, TempleMapScriptIndex = 25, ArTempleMapScriptIndex = 745;
    public static string StartingKitKey(int map) => $"start:{map}:artemple-initial-inven";

    // The Temple caves (initial map 3, arcaves) or canonical Temple Entrance (initial map 126, artemple) get the kit;
    // the spear borrows the header of a spear the MAP places (same PID: FID and flags of the original object, hand/worn flags cleared),
    // since artemple.int's Initial_Inven creates it from PID_SPEAR (7).
    private void InstallStartingInventory(WorldArea area)
    {
        MapDocument map = area.Map;
        if (map.Prefix.Header.MapIndex != InitialMap
            || map.Prefix.Header.ScriptIndex is not (TempleMapScriptIndex or ArTempleMapScriptIndex)) return;
        MapObject? model = map.ObjectLayers.SelectMany(l => l.Objects).SelectMany(o => o.Inventory).Select(e => e.Object)
            .Where(o => o.Header.Pid == StartingSpearPid).OrderBy(o => o.Offset).FirstOrDefault();
        if (model == null || map.Prototypes.All(p => p.Pid != StartingSpearPid)) return;
        string key = StartingKitKey(map.Prefix.Header.MapIndex);
        // Created by the script, not read from the MAP: no original object ID or binary offset is invented.
        var spear = model with
        {
            Key = key + ":spear", Offset = -1, RecordLength = 0, SubtreeLength = 0,
            Header = model.Header with { Id = -1, Tile = -1, Flags = model.Header.Flags & ~0x07000001, Sid = -1, ScriptIndex = -1 },
        };
        var kit = new MapObject(key, -1, 0, 0, 0,
            new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, -1, 0, 0, -1, 0, 0, 0, 0, -1, -1),
            1, 1, 0, 1, new Dictionary<string, int>(), new[] { new InventoryEntry(-1, 1, spear) });
        area.Items.InstallStartingKit(kit);
    }

    /// <summary>A carried item that came from the new game's starting kit (not collected in the world).</summary>
    public bool IsStartingItem(CarriedItem item) => item.Map == InitialMap && item.OwnerKey == StartingKitKey(InitialMap);
    /// <summary>The carried items collected in the world: Carried without the starting kit.</summary>
    public CarriedItem[] CollectedItems => Carried.Where(i => !IsStartingItem(i)).ToArray();
    public long CollectedCount => CollectedItems.Sum(i => (long)i.Quantity);
    public long? CollectedWeight => CarryWeight.Total(CollectedItems.Select(item => (UnitWeight(item.Map, item.Source), item.Quantity)));

    /// <summary>The kit's spear into the carried items (new game; a checkpoint made before the kit existed).</summary>
    private void TakeStartingInventory()
    {
        if (_areas.TryGetValue(InitialMap, out WorldArea? area)) area.Items.TakeStartingKit(StartingKitKey(InitialMap));
    }
}
