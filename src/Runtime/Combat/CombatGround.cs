using System;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// An item lying on the fight's map that _ai_search_environ may find (objectListCreate OBJ_TYPE_ITEM): a weapon, with its
/// modes and load, a drug, or ammunition with its rounds. <see cref="Quantity"/> units lie there; CE picks the whole stack up.
/// </summary>
public sealed class CombatGroundItem
{
    public string Key { get; }
    public int Hex { get; }
    public int Elevation { get; }
    public int Pid { get; }
    public int Quantity { get; }
    /// <summary>The weapon, for a weapon (its <see cref="CarriedWeapon.ItemKey"/> is this item's key); null otherwise.</summary>
    public CarriedWeapon? Weapon { get; init; }
    /// <summary>The weapon's PRO animation code and attack modes, for the picker's art check.</summary>
    public int AnimationCode { get; init; }
    public WeaponAttackMode PrimaryMode { get; init; }
    public WeaponAttackMode SecondaryMode { get; init; }
    /// <summary>The drug, for a drug; null otherwise.</summary>
    public DrugPrototypeData? Drug { get; init; }
    /// <summary>The ammunition, for ammunition (its stack's <see cref="Rounds"/>: full boxes less what its top box misses).</summary>
    public AmmoPrototypeData? Ammo { get; init; }
    public int Rounds { get; init; }
    /// <summary>The stack's carry weight; null when unknown (a unit thrown in this fight).</summary>
    public long? Weight { get; init; }
    /// <summary>
    /// A companion played by its packet may take it into its bag: a drug the save accounts for as consumed, or a weapon the
    /// companion could equip (no thrown or flame weapon, a gun of one unit), with its weight known.
    /// </summary>
    public bool PartyPickable { get; init; }

    public CombatGroundItem(string key, int hex, int elevation, int pid, int quantity)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Ground item key is required.", nameof(key));
        if (quantity < 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        Key = key; Hex = hex; Elevation = elevation; Pid = pid; Quantity = quantity;
    }
}

public enum CritterItemMoveKind { PickUp, Throw, Drug, Spend }

/// <summary>
/// One change an AI critter made to the items of the fight, in the order it happened, applied with the fight: it picked
/// up a ground item, threw a unit of a weapon (landing on <see cref="LandingHex"/>), took a unit of a drug, or threw a
/// grenade that burst (the unit is gone).
/// </summary>
public sealed record CritterItemMove(CritterItemMoveKind Kind, string CritterId, string ItemKey, int Quantity, int LandingHex = -1, int Elevation = 0);
