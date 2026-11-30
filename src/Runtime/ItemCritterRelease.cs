using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed partial class ItemTransferSession
{
    // CE _action_ranged: a critter's throw takes a unit of its own MAP item (itemRemove) and the projectile stays where it
    // lands. Those units count as taken out of the critter, as if collected, and lie on the ground (a ground row the dude or
    // another critter may pick up). The ledger lets a checkpoint keep units taken from a critter that still lives.
    private readonly Dictionary<string, ConsumedItem> _released = new(StringComparer.Ordinal);
    internal int ReleasedQuantity(string itemKey) => _released.GetValueOrDefault(itemKey)?.Quantity ?? 0;

    /// <summary>A critter threw units of its own MAP item onto <paramref name="place"/>; false when it holds fewer.</summary>
    internal bool ReleaseByCritter(string critter, string itemKey, ActorLocation place, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (quantity <= 0 || !HexNavigation.Valid(place.Hex) || place.Elevation is < 0 or > 2 || !_bodies.Contains(critter)
            || Balance(critter, itemKey) is not { Remaining: var remaining } || remaining < quantity) return false;
        TakenItem? taken = _taken.GetValueOrDefault(itemKey);
        if (taken != null && taken.OwnerKey != critter) return false;
        _taken[itemKey] = new(critter, itemKey, quantity + (taken?.Quantity ?? 0));
        _released[itemKey] = new(critter, itemKey, quantity + ReleasedQuantity(itemKey));
        var spot = place with { Rotation = 0 };
        int index = _ground.FindIndex(g => g.ItemKey == itemKey && g.Place == spot);
        if (index >= 0) _ground[index] = _ground[index] with { Quantity = checked(_ground[index].Quantity + quantity) };
        else _ground.Add(new GroundItem(critter, itemKey, quantity, spot));
        Revision++; return true;
    }

    /// <summary>A critter picks its own thrown units back up: they return to its MAP inventory.</summary>
    internal bool Unrelease(GroundItem row)
    {
        int index = _ground.IndexOf(row);
        if (index < 0 || ReleasedQuantity(row.ItemKey) < row.Quantity || _released[row.ItemKey].OwnerKey != row.OwnerKey
            || _taken.GetValueOrDefault(row.ItemKey) is not { } taken || taken.Quantity < row.Quantity) return false;
        _ground.RemoveAt(index);
        if (taken.Quantity == row.Quantity) _taken.Remove(row.ItemKey); else _taken[row.ItemKey] = taken with { Quantity = taken.Quantity - row.Quantity };
        int left = ReleasedQuantity(row.ItemKey) - row.Quantity;
        if (left == 0) _released.Remove(row.ItemKey); else _released[row.ItemKey] = _released[row.ItemKey] with { Quantity = left };
        Revision++; return true;
    }

    /// <summary>The units of a floor item (a loose MAP item) a critter picks up become collected, ready to store with it.</summary>
    internal bool TakeForCritter(string ownerKey, string itemKey, int quantity)
    {
        if (quantity <= 0 || !_floor.Contains(ownerKey) || Eligibility(ownerKey, itemKey, out _, out InventoryEntry? entry) != ItemTakeStatus.Ready) return false;
        TakenItem? taken = _taken.GetValueOrDefault(itemKey);
        if (taken != null && taken.OwnerKey != ownerKey || entry!.Quantity - (taken?.Quantity ?? 0) - DestroyedQuantity(itemKey) < quantity) return false;
        _taken[itemKey] = new(ownerKey, itemKey, quantity + (taken?.Quantity ?? 0));
        Revision++; return true;
    }

    internal ConsumedItem[] CaptureReleased() => _released.Values.OrderBy(r => r.ItemKey, StringComparer.Ordinal).ToArray();

    /// <summary>Before body loot: each row names a critter's own MAP item and stays within its quantity.</summary>
    internal void RestoreReleased(IEnumerable<ConsumedItem> rows)
    {
        foreach (var row in rows)
        {
            if (row?.OwnerKey == null || row.ItemKey == null || row.Quantity <= 0 || !_bodies.Contains(row.OwnerKey)
                || _owners[row.OwnerKey].Inventory.FirstOrDefault(e => e.Object.Key == row.ItemKey) is not { } entry
                || row.Quantity + DestroyedQuantity(row.ItemKey) > entry.Quantity || !_released.TryAdd(row.ItemKey, row))
                throw new InvalidDataException("Checkpoint unit a critter threw is invalid.");
        }
        Revision++;
    }
}
