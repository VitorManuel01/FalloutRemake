using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>An item a debug grant can hand over: which container holds it and how many are left there.</summary>
public sealed record DebugGrantableItem(string OwnerKey, string ItemKey, int Pid, int Quantity, int Elevation, MapObject Source);

/// <summary>
/// Bloco F #16: development cheats for manual testing. They are only reachable from the debug panel, which the preview
/// shows only with --debug-cheats, and they go through the same rules and records as play: a granted item is taken from a
/// container of the current map (its origin, weight and checkpoint stay valid) as if the player stood beside it, and the
/// hostiles killed out of combat are recorded as fight losses with their XP.
/// </summary>
public sealed partial class WorldSession
{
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
