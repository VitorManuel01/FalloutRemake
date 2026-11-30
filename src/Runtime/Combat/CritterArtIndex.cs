using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// The critter art names of art/critters/critters.lst and the art files present, for CE artExists on a critter's attack
/// animations (_ai_can_use_weapon, _ai_try_attack's punch check). Weapon animations are built at rotation NE (buildFid), so
/// the file checked is art/critters/&lt;name&gt;&lt;weapon&gt;&lt;animation&gt;.frm.
/// </summary>
public sealed class CritterArtIndex
{
    private readonly IReadOnlyList<string> _names;
    private readonly Lazy<HashSet<string>> _files;

    public CritterArtIndex(IReadOnlyList<string> critterListLines, Func<IEnumerable<string>> artFiles)
    {
        ArgumentNullException.ThrowIfNull(critterListLines); ArgumentNullException.ThrowIfNull(artFiles);
        // artReadList: each line up to the first of " ,;\r\t\n", at most 12 characters.
        _names = critterListLines.Select(line =>
        {
            int end = line.IndexOfAny(new[] { ' ', ',', ';', '\r', '\t', '\n' });
            string name = end < 0 ? line : line[..end];
            return (name.Length > 12 ? name[..12] : name).ToLowerInvariant();
        }).ToArray();
        _files = new(() => artFiles().ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The critters.lst name of a critter FID (its low 12 bits); null past the list.</summary>
    public string? Name(int fid) => (fid & 0xFFF) is int index && index < _names.Count && _names[index].Length > 0 ? _names[index] : null;

    /// <summary>artExists for the animation a weapon mode plays (_attack_anim), with the weapon's animation code.</summary>
    public bool Animates(int fid, int weaponAnimationCode, WeaponAttackMode mode) =>
        Name(fid) is { } name && Suffix(weaponAnimationCode, mode) is { } suffix && _files.Value.Contains($"art/critters/{name}{suffix}.frm");

    /// <summary>
    /// CE _art_get_code for the animation _attack_anim gives a weapon mode: punch "aq", kick "ar", a throw "dm" (knife), "gm"
    /// (spear) or "as"; swing, thrust, single, burst and flame (continuous) take the weapon letter ('d' + code - 1) and 'g',
    /// 'f', 'j', 'k', 'l'. Null where CE builds no name (a weapon animation with no weapon code, or a code past 10).
    /// </summary>
    public static string? Suffix(int weaponAnimationCode, WeaponAttackMode mode)
    {
        const int Knife = 1, Spear = 4, Count = 11;
        if (weaponAnimationCode is < 0 or >= Count) return null;
        char? Weapon(char animation) => weaponAnimationCode == 0 ? null : animation;
        char? animationLetter = mode switch
        {
            WeaponAttackMode.Swing => Weapon('g'),
            WeaponAttackMode.Thrust => Weapon('f'),
            WeaponAttackMode.Single => Weapon('j'),
            WeaponAttackMode.Burst => Weapon('k'),
            WeaponAttackMode.Flame => Weapon('l'),
            _ => '\0'
        };
        return mode switch
        {
            WeaponAttackMode.None => "aa",
            WeaponAttackMode.Punch => "aq",
            WeaponAttackMode.Kick => "ar",
            WeaponAttackMode.Throw => weaponAnimationCode == Knife ? "dm" : weaponAnimationCode == Spear ? "gm" : "as",
            _ => animationLetter is char letter ? $"{(char)('d' + weaponAnimationCode - 1)}{letter}" : null
        };
    }
}
