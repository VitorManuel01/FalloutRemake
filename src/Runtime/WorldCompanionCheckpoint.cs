using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record SavedCompanionAmmo([property: JsonRequired] HeldItem Source, [property: JsonRequired] int Rounds);

/// <summary>Optional v14 companion state. StoredItem keeps custody and SavedFirearms keeps magazine loads.</summary>
public sealed record SavedCompanionEquipment([property: JsonRequired] int Map, [property: JsonRequired] string Key,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HeldItem? Weapon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedCompanionAmmo[]? Ammo = null);

public sealed partial class WorldSession
{
    private SavedCompanionEquipment[]? CaptureCompanionEquipment()
    {
        if (_companionEquipment.Count == 0) return null;
        return _companionEquipment.OrderBy(pair => pair.Key.Map).ThenBy(pair => pair.Key.Key, StringComparer.Ordinal)
            .Select(pair =>
            {
                SavedCompanionAmmo[] ammo = pair.Value.AmmoRounds.OrderBy(a => a.Key.Map).ThenBy(a => a.Key.ItemKey, StringComparer.Ordinal)
                    .Select(a => new SavedCompanionAmmo(a.Key, a.Value)).ToArray();
                return new SavedCompanionEquipment(pair.Key.Map, pair.Key.Key, pair.Value.Weapon, ammo.Length > 0 ? ammo : null);
            }).ToArray();
    }

    // The campaign supplies the recruitment rule. A save can only refer to identities that rule recognizes.
    // Install them before restoring combat, which uses them to validate survivors, deaths and zero-XP kills.
    private void RestoreCompanionRoster(SavedCompanionEquipment[]? saved, Func<MapDocument, MapObject, bool>? companionEligible)
    {
        if (saved == null) return;
        if (saved.Length == 0)
            throw new InvalidDataException("Checkpoint companions require a recognized recruitment roster.");

        foreach (SavedCompanionEquipment companion in saved)
        {
            if (companion?.Key is not { Length: > 0 } key || !_enteredMaps.Contains(companion.Map)
                || CompanionSource(companion.Map, key) is not { } source
                || !(IsKlamathSulik(companion.Map, source) ? RecruitedSulik(companion.Map, source)
                    : companionEligible?.Invoke(_areas[companion.Map].Map, source) == true)
                || HumanCompanionStrength(companion.Map, source) is not int strength
                || !_companionEquipment.TryAdd((companion.Map, key), new(strength)))
                throw new InvalidDataException("Checkpoint companion identity is invalid.");
        }
    }

    private bool CompanionStorageDestination(int map, string destination) =>
        destination.StartsWith(CompanionDestinationPrefix, StringComparison.Ordinal)
        && _companionEquipment.ContainsKey((map, destination[CompanionDestinationPrefix.Length..]));

    // Custody and global magazine loads have already been restored. Match each equipped weapon and box with its exact source.
    private void RestoreCompanionEquipment(SavedCompanionEquipment[]? saved)
    {
        var ammoBySource = new Dictionary<HeldItem, (CarriedItem Item, int Box, long Boxes, long Rounds)>();
        foreach (SavedCompanionEquipment companion in saved ?? Array.Empty<SavedCompanionEquipment>())
        {
            CompanionEquipment equipment = _companionEquipment[(companion.Map, companion.Key)];
            var items = CompanionStock(companion.Key, companion.Map).Select(stock => stock.Item).ToDictionary(StockIdentity);
            // A loaded gun can be heavier after combat. The same stock with empty magazines must fit.
            long? baseWeight = CarryWeight.Total(items.Values.Select(item => (
                InventoryPrototype(item.Map, item.Source) is { } prototype
                    ? CarryWeight.UnitWeight(prototype, item.Source, (AmmoPid: -1, Rounds: 0))
                    : null, item.Quantity)));
            if (!baseWeight.HasValue || baseWeight.Value > CarryWeight.CapacityForStrength(equipment.Strength))
                throw new InvalidDataException("Checkpoint companion custody exceeds the member's base carry capacity.");

            if (companion.Weapon is { } weapon)
            {
                if (weapon.ItemKey == null || !items.TryGetValue(weapon, out CarriedItem? held)
                    || PrototypeOf(held) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype
                    || CompanionWeaponFor(held, equipment.Strength, prototype) == null)
                    throw new InvalidDataException("Checkpoint equipment names an incompatible or unowned weapon.");
                equipment.Weapon = weapon;
            }

            var boxes = items.Values.Select(item => (Item: item, Size: Box(item.Map, item.Source)))
                .Where(box => box.Size > 0).ToDictionary(box => StockIdentity(box.Item));
            if (companion.Ammo is { Length: 0 } || (companion.Ammo?.Length ?? 0) != boxes.Count)
                throw new InvalidDataException("Checkpoint companion ammunition does not match its custody.");

            foreach (SavedCompanionAmmo ammo in companion.Ammo ?? Array.Empty<SavedCompanionAmmo>())
            {
                if (ammo?.Source?.ItemKey == null || !boxes.Remove(ammo.Source, out var stack))
                    throw new InvalidDataException("Checkpoint ammunition names a duplicate or unowned box.");
                long capacity = (long)stack.Item.Quantity * stack.Size;
                if (ammo.Rounds <= capacity - stack.Size || ammo.Rounds > capacity)
                    throw new InvalidDataException("Checkpoint companion ammunition rounds do not fit their boxes.");
                equipment.AmmoRounds.Add(ammo.Source, ammo.Rounds);
                var prior = ammoBySource.GetValueOrDefault(ammo.Source);
                ammoBySource[ammo.Source] = (stack.Item, stack.Size, prior.Boxes + stack.Item.Quantity, prior.Rounds + ammo.Rounds);
            }
        }

        // A source's partial top box can move between several members, the player and the original owner.
        // Dropped and stored boxes outside the party are full. No loose pool can create extra rounds.
        foreach (var (item, box, companionBoxes, companionRounds) in ammoBySource.Values)
        {
            if (_areas[item.Map].Items.Balance(item.OwnerKey, item.Source.Key) is not { } balance)
                throw new InvalidDataException("Checkpoint companion ammunition has no original stock.");
            var (playerDeficit, ownerDeficit) = Deficits(item.Map, item.Source, box);
            long ownerRounds = Math.Max(0, (long)balance.Remaining * box - ownerDeficit);
            long otherRounds = ((long)balance.Carried + balance.InCustody + balance.OnGround - companionBoxes) * box - playerDeficit;
            long initialRounds = ((long)balance.Original - 1) * box + Math.Clamp(item.Source.State.GetValueOrDefault("ammoQuantity", box), 0, box);
            if (ownerRounds + otherRounds + companionRounds > initialRounds)
                throw new InvalidDataException("Checkpoint companion ammunition exceeds the original loose rounds.");
        }
    }
}
