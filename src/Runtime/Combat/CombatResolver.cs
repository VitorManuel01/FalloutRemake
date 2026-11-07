using System;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// Hit chance from CE attackDetermineToHit, no perks, lighting or line-of-fire crowding: the weapon's Strength requirement
/// (-20 per missing point, for any attacker with a weapon), the player's One Hander trait (-40 with a two-handed weapon,
/// +20 with any other, never bare-handed), the hit location's penalty (halved for melee and unarmed), +40 against a prone
/// target, -25 for a blind attacker. The only project rule is the final clamp: CE caps at 95 with no floor; the roadmap
/// fixes 5..95. An explicit COV-001 profile can add cover terms or fully block the attack; defaults retain the CE path.
/// </summary>
public static class CombatResolver
{
    public const int MinimumChance = 5, MaximumChance = 95, BlindPenalty = 25, AccurateBonus = 20, ScopeMinimumDistance = 8;

    public static int Reach(CombatantState attacker, CombatantState target) => FalloutGrid.Distance(attacker.Hex, target.Hex);

    /// <param name="fromHex">_determine_to_hit_from_tile: as if the attacker stood there.</param>
    /// <param name="useDistance">False for _determine_to_hit_no_range: no range term, but CE still adds a positive perception bonus.</param>
    /// <param name="crittersOnLine">Standing critters between attacker and target (_combat_is_shot_blocked): -10 each for a ranged or thrown attack.</param>
    public static ToHitBreakdown ToHit(CombatantState attacker, CombatantState target, HitLocation location = HitLocation.Uncalled,
        int? fromHex = null, bool useDistance = true, int crittersOnLine = 0, CoverKind cover = CoverKind.None)
    {
        CombatWeapon weapon = attacker.Weapon;
        int skill = attacker.Stats.Skill(weapon.SkillIndex), distance = 0;
        if (weapon.IsRanged)
        {
            // The weapon's perk sets the perception multiplier: Long Range 4, Scope Range 5 (closer than 8 hexes it costs the
            // missing distance instead), others 2. Sharpshooter adds 2 PE per rank to the dude's range term.
            int perception = attacker.Perception + (attacker.IsPlayer ? 2 * attacker.Stats.Perks.Rank(FalloutRemake.Runtime.Perk.Sharpshooter) : 0);
            int multiplier = weapon.WeaponPerk switch { FalloutRemake.Runtime.Perk.WeaponLongRange => 4, FalloutRemake.Runtime.Perk.WeaponScopeRange => 5, _ => 2 };
            int minimum = weapon.WeaponPerk == FalloutRemake.Runtime.Perk.WeaponScopeRange ? ScopeMinimumDistance : 0;
            int modifier = useDistance ? FalloutGrid.Distance(fromHex ?? attacker.Hex, target.Hex) : 0;
            modifier = modifier >= minimum ? modifier - multiplier * (attacker.IsPlayer ? perception - 2 : perception) : modifier + minimum;
            modifier = Math.Max(modifier, -2 * perception);
            distance = modifier * (modifier >= 0 && (attacker.Conditions & DamageFlags.Blind) != 0 ? -12 : -4);
            if (!useDistance && distance <= 0) distance = 0;
            if (useDistance) distance -= 10 * crittersOnLine;
        }
        int strength = StrengthShortfall(attacker) * 20;
        int oneHander = attacker.IsPlayer && attacker.Stats.OneHander && weapon.IsItem ? (weapon.TwoHanded ? -40 : 20) : 0;
        if (cover is < CoverKind.None or > CoverKind.Corner) throw new ArgumentOutOfRangeException(nameof(cover));
        if (!weapon.IsRanged) cover = CoverKind.None;
        // The recommended DEC-002 rule is available only through an explicitly supplied cover profile.
        int coverPenalty = cover switch { CoverKind.Half => 20, CoverKind.Corner => 40, _ => 0 };
        int coverArmorClass = cover == CoverKind.Half ? 10 : 0;
        int armorClass = Math.Max(0, target.EffectiveArmorClass + coverArmorClass + (weapon.Ammo?.ArmorClassModifier ?? 0));
        int penalty = weapon.IsRanged ? CriticalRules.Penalty(location) : CriticalRules.Penalty(location) / 2;
        int prone = target.Prone ? CriticalRules.ProneTargetBonus : 0;
        int accurate = weapon.WeaponPerk == FalloutRemake.Runtime.Perk.WeaponAccurate ? AccurateBonus : 0;
        int blind = (attacker.Conditions & DamageFlags.Blind) != 0 ? BlindPenalty : 0;
        // Raw stays uncapped for the HUD's arithmetic; CE's own value is Math.Min(Raw, 95).
        int raw = skill + distance + oneHander - strength - armorClass + penalty - blind + prone + accurate - coverPenalty;
        bool blocked = cover == CoverKind.Full;
        return new ToHitBreakdown(skill, weapon.SkillIndex, distance, strength, armorClass, raw, blocked ? 0 : Math.Clamp(raw, MinimumChance, MaximumChance), prone, penalty, blind,
            oneHander, accurate, coverPenalty, coverArmorClass, cover, blocked);
    }

    /// <summary>
    /// Strength points the attacker lacks for its weapon (weaponGetMinStrengthRequired − critterGetStat(ST)); 0 when strong
    /// enough or bare-handed. The player's ST already holds a worn armor's perk; the Weapon Handling perk (−3) is not modeled.
    /// </summary>
    public static int StrengthShortfall(CombatantState attacker) => Math.Max(0, attacker.Weapon.MinStrength - attacker.Stats.Special.Strength
        - (attacker.IsPlayer && attacker.Stats.Perks.Has(FalloutRemake.Runtime.Perk.WeaponHandling) ? 3 : 0));

    /// <summary>Percentile hit: rolls 1–100 and hits when the roll does not exceed the chance.</summary>
    public static bool Hits(int chance, int roll) => roll is >= 1 and <= 100 ? roll <= chance : throw new ArgumentOutOfRangeException(nameof(roll));
}
