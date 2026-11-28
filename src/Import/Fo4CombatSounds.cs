using System;
using System.Collections.Generic;

namespace FalloutRemake.Import;

/// <summary>What a combat sound is for; the classic Fallout 2 path alone cannot tell an attack cry from a pain cry.</summary>
public enum CombatSoundCue { WeaponSwing, WeaponHit, ThrowFlight, WeaponReady, WeaponHolster, CreatureAttack, CreatureHurt, CreatureDeath }

/// <summary>
/// Bloco F audio review: the curated Fallout 4 combat sounds (Assets/Audio/FO4, see its fo4_sfx_manifest.json) that replace
/// the classic ACM ones when the "Fallout 4" sound set is chosen. Only what the set covers is replaced: melee/spear
/// handling and the Temple creatures (giant ant, radscorpion). Firearms, UI and human voices keep the classic sounds.
/// </summary>
public static class Fo4CombatSounds
{
    public const string Root = "res://Assets/Audio/FO4/";
    public const int GiantAntPid = 0x0100017E, RadscorpionPid = 0x01000005,
        LittleGeckoPid = 0x01000050, ToughGeckoPid = 0x01000051,
        GoldenGeckoPid = 0x01000053, ToughGoldenGeckoPid = 0x01000056;

    /// <summary>The files of each category, as extracted (tools: scratch extract_fo4_sfx.py &amp; Export-GeckoExtraAnims.py).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Files = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["spear_swing"] = new[] { "fx_swing_blade_medium_01", "fx_swing_blade_medium_02", "fx_swing_blade_medium_03" },
        ["spear_hit"] = new[] { "wpn_impact_blade_medium_flesh_01", "wpn_impact_blade_medium_flesh_02" },
        ["spear_ready"] = new[] { "wpn_genericmeleelarge_equipup_01" },
        ["spear_holster"] = new[] { "wpn_genericmelee_equipdown_01" },
        ["unarmed_swing"] = new[] { "wpn_swing_unarmed_01", "wpn_swing_unarmed_02", "wpn_swing_unarmed_03" },
        ["unarmed_hit"] = new[] { "wpn_impact_unarmed_flesh_01", "wpn_impact_unarmed_flesh_02", "wpn_impact_unarmed_flesh_03" },
        ["throw_flight"] = new[] { "wpn_melee_swing_b_01", "wpn_melee_swing_b_02" },
        ["ant_attack"] = new[] { "npc_ant_attack_01", "npc_ant_attack_02", "npc_ant_attack_03" },
        ["ant_hurt"] = new[] { "npc_ant_injured_01", "npc_ant_injured_02", "npc_ant_injured_03", "npc_ant_injured_04" },
        ["ant_death"] = new[] { "npc_ant_death_01", "npc_ant_death_02" },
        ["scorpion_attack"] = new[] { "npc_radscorpion_attack_a_01", "npc_radscorpion_attack_b_01", "npc_radscorpion_attack_c_01", "npc_radscorpion_attack_d_01", "npc_radscorpion_attack_e_01" },
        ["scorpion_hurt"] = new[] { "npc_radscorpion_injured_01", "npc_radscorpion_injured_02", "npc_radscorpion_injured_03" },
        ["scorpion_death"] = new[] { "npc_radscorpion_death_a_01", "npc_radscorpion_death_b_01", "npc_radscorpion_death_c_01" },
        ["gecko_attack"] = new[] { "npc_gecko_chomp_01", "npc_gecko_chomp_02", "npc_gecko_chomp_03", "npc_gecko_claw_atk_vox_01", "npc_gecko_claw_atk_vox_02", "npc_gecko_claw_atk_vox_03" },
        ["gecko_hurt"] = new[] { "npc_gecko_painvox_01", "npc_gecko_painvox_02", "npc_geckosm_pain_01", "npc_geckosm_pain_02" },
        ["gecko_death"] = new[] { "npc_gecko_death_01", "npc_gecko_death_02", "npc_gecko_death_03", "npc_gecko_death_04" },
        ["explosive"] = new[] { "fx_explosion_c4_01", "fx_explosion_c4_02", "fx_explosion_rubble_01", "wpn_grenademine_armed_01", "wpn_mine_tick" },
    };

    public static readonly string[] ExplosiveDetonatePaths =
    {
        Root + "explosive/fx_explosion_c4_01.wav",
        Root + "explosive/fx_explosion_c4_02.wav",
    };
    public const string ExplosiveRubblePath = Root + "explosive/fx_explosion_rubble_01.wav";
    public const string ExplosiveArmPath = Root + "explosive/wpn_grenademine_armed_01.wav";
    public const string ExplosiveTickPath = Root + "explosive/wpn_mine_tick.wav";

    /// <summary>
    /// The category for a cue: weapon cues by the weapon's PRO sound code (melee codes and the spear's '8'), creature cues by
    /// the critter PID. Null keeps the classic sound.
    /// </summary>
    public static string? Category(CombatSoundCue cue, char weaponSoundCode = '\0', int? critterPid = null)
    {
        bool melee = char.ToLowerInvariant(weaponSoundCode) is '8' or '3' or '4' or '6';
        string? creature = critterPid switch
        {
            GiantAntPid => "ant",
            RadscorpionPid => "scorpion",
            LittleGeckoPid or ToughGeckoPid or GoldenGeckoPid or ToughGoldenGeckoPid => "gecko",
            _ => null
        };
        bool unarmed = (weaponSoundCode is ' ' or '\0') && creature == null && !CombatSfxResolver.IsNonHumanCreature(critterPid);
        return cue switch
        {
            CombatSoundCue.WeaponSwing when melee => "spear_swing",
            CombatSoundCue.WeaponHit when melee => "spear_hit",
            CombatSoundCue.WeaponSwing when unarmed => "unarmed_swing",
            CombatSoundCue.WeaponHit when unarmed => "unarmed_hit",
            CombatSoundCue.ThrowFlight => "throw_flight",
            CombatSoundCue.WeaponReady when melee => "spear_ready",
            CombatSoundCue.WeaponHolster when melee => "spear_holster",
            CombatSoundCue.CreatureAttack when creature != null => creature + "_attack",
            CombatSoundCue.CreatureHurt when creature != null => creature + "_hurt",
            CombatSoundCue.CreatureDeath when creature != null => creature + "_death",
            _ => null
        };
    }

    /// <summary>The res:// file for a category and a variant (rotating through the category's files), or null.</summary>
    public static string? PathFor(string? category, int variant)
    {
        if (category == null || !Files.TryGetValue(category, out string[]? files) || files.Length == 0) return null;
        return $"{Root}{category}/{files[Math.Abs(variant % files.Length)]}.wav";
    }
}
