using System;
using System.Collections.Generic;

namespace FalloutRemake.Import;

/// <summary>
/// Resolves classic Fallout 2 combat sound effect paths (<c>sound/sfx/*.acm</c>) following Fallout 2 CE <c>gsound</c>
/// naming conventions with existence-checked fallbacks. Pure .NET, decoupled from Godot.
/// </summary>
public static class CombatSfxResolver
{
    public const string CombatStart = "sound/sfx/icombat1.acm";
    public const string CombatEnd = "sound/sfx/icombat2.acm";
    public const string DefaultReload = "sound/sfx/ammo.acm";
    public const int GiantAntPid = 0x0100017E;
    public const int RadscorpionPid = 0x01000005;
    public const int DogPid = 0x01000009;
    public const int BrahminPid = 0x0100000A;
    public const int RatPid = 0x0100000B;
    public const int SporePlantPid = 0x01000010;
    public const int RepairBotPid = 0x01000049;
    public const int SentryBotPid = 0x0100004E;
    public const int LittleGeckoPid = 0x01000050;
    public const int ToughGeckoPid = 0x01000051;
    public const int GoldenGeckoPid = 0x01000053;
    public const int ToughGoldenGeckoPid = 0x01000056;
    public const int MoleRatPid = 0x0100006E;
    public const int PigRatPid = 0x0100006F;
    public const int ToughPigRatPid = 0x01000071;
    public const int WeakBrahminPid = 0x01000072;
    public const int MrHandyPid = 0x010000AC;
    public const int KeengRaatPid = 0x01000135;

    private static readonly string[] AntDeathSuffixes = { "bl", "be", "bf", "bi", "ba" };
    private static readonly string[] ScorpionDeathSuffixes = { "bl", "be", "bh", "bk", "ba" };
    private static readonly string[] GeckoDeathSuffixes = { "ba", "bb", "bd", "be", "bf", "bg", "bi", "bl", "bm" };
    private static readonly string[] BrahminDeathSuffixes = { "ba", "bb", "be", "bf", "bh", "bi", "bk", "bl" };
    private static readonly string[] DogDeathSuffixes = { "ba", "bd", "be", "bf", "bh", "bi", "bk", "bl" };
    private static readonly string[] PlantDeathSuffixes = { "ba", "bb", "bd", "be", "bf", "bh", "bi", "bl" };
    private static readonly string[] RatDeathSuffixes = { "ba", "bd", "be", "bf", "bh", "bk", "bl" };
    private static readonly string[] MoleRatDeathSuffixes = { "ba", "bb", "bd", "be", "bf", "bh" };
    private static readonly string[] MrHandyDeathSuffixes = { "ba", "bk", "bl" };
    private static readonly string[] SentryBotDeathSuffixes = { "ba", "bl" };
    private static readonly string[] RepairBotDeathSuffixes = { "ba", "bb", "bd", "bi", "bl" };
    private static readonly string[] HumanNormalDeathSuffixes = { "ba", "bb", "bd", "be" };
    private static readonly string[] HumanHeavyDeathSuffixes = { "bf", "bg", "bh", "bi", "bj", "bk", "bl", "bm" };

    /// <summary>True for non-human creatures and robots whose attacks/dodges/deaths must never play human voice or fist SFX.</summary>
    public static bool IsNonHumanCreature(int? pid) => pid is GiantAntPid or RadscorpionPid or DogPid or BrahminPid or WeakBrahminPid
        or RatPid or MoleRatPid or PigRatPid or ToughPigRatPid or KeengRaatPid or SporePlantPid
        or LittleGeckoPid or ToughGeckoPid or GoldenGeckoPid or ToughGoldenGeckoPid
        or MrHandyPid or SentryBotPid or RepairBotPid;

    /// <summary>True for mechanical robot critters (Mr. Handy, Sentry Bot, Repair Bot).</summary>
    public static bool IsRobotCreature(int? pid) => pid is MrHandyPid or SentryBotPid or RepairBotPid;

    /// <summary>Returns the classic critter audio prefix (<c>maantt</c>, <c>mascrp</c>, <c>mabrom</c>, <c>maddog</c>, <c>mathng</c>, <c>magko2</c>, <c>magcko</c>, <c>mahand</c>, <c>marobo</c>, <c>marobt</c>, <c>masrat</c>, <c>mamrat</c>, <c>hfxxxx</c>, <c>hmxxxx</c>).</summary>
    public static string CritterPrefix(int? pid, int gender = 0) => pid switch
    {
        GiantAntPid => "maantt",
        RadscorpionPid => "mascrp",
        BrahminPid or WeakBrahminPid => "mabrom",
        DogPid => "maddog",
        SporePlantPid => "mathng",
        LittleGeckoPid or ToughGeckoPid => "magko2",
        GoldenGeckoPid or ToughGoldenGeckoPid => "magcko",
        RatPid => "masrat",
        MoleRatPid or PigRatPid or ToughPigRatPid or KeengRaatPid => "mamrat",
        MrHandyPid => "mahand",
        SentryBotPid => "marobo",
        RepairBotPid => "marobt",
        _ => gender == 1 ? "hfxxxx" : "hmxxxx"
    };

    /// <summary>Weapon ready/draw sound (<c>wr&lt;sc&gt;1xxx1.acm</c> -> <c>wr&lt;sc&gt;xxxx1.acm</c>, with classic melee fallbacks for codes like Spear <c>'8'</c>).</summary>
    public static string? WeaponReady(char soundCode, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        if (!ValidSoundCode(soundCode, out char sc)) return null;
        if (FirstExisting(exists, $"sound/sfx/wr{sc}1xxx1.acm", $"sound/sfx/wr{sc}xxxx1.acm") is { } gunReady)
            return gunReady;

        return sc switch
        {
            '8' => FirstExisting(exists, "sound/sfx/spear.acm", "sound/sfx/wa81xxx1.acm"),
            '3' or '4' => FirstExisting(exists, "sound/sfx/knife.acm", $"sound/sfx/wa{sc}1xxx1.acm"),
            '6' => FirstExisting(exists, "sound/sfx/club.acm", "sound/sfx/wa61xxx1.acm"),
            _ => FirstExisting(exists, $"sound/sfx/wa{sc}1xxx1.acm")
        };
    }

    /// <summary>
    /// Attack/swing/shot SFX and optional thrown projectile whoosh (<c>wf&lt;sc&gt;1xxx1.acm</c>).
    /// When unarmed or natural critter attack, falls back to critter prefix + <c>aq</c>/<c>aa</c>/<c>ar</c>.
    /// </summary>
    public static (string? Attack, string? ThrowFlight) WeaponAttack(char soundCode, bool secondaryMode, bool throws,
        int? attackerPid, int gender, int variant, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        int v = (variant & 1) == 0 ? 1 : 2;
        if (ValidSoundCode(soundCode, out char sc))
        {
            char mode = secondaryMode ? '2' : '1';
            string? attack = FirstExisting(exists,
                $"sound/sfx/wa{sc}{mode}xxx{v}.acm",
                $"sound/sfx/wa{sc}{mode}xxx1.acm",
                $"sound/sfx/wa{sc}1xxx{v}.acm",
                $"sound/sfx/wa{sc}1xxx1.acm");
            string? flight = throws
                ? FirstExisting(exists,
                    $"sound/sfx/wf{sc}1xxx1.acm",
                    $"sound/sfx/wf{sc}2xxx1.acm",
                    $"sound/sfx/wa{sc}2xxx1.acm",
                    $"sound/sfx/wa{sc}1xxx1.acm")
                : null;
            return (attack, flight);
        }

        string prefix = CritterPrefix(attackerPid, gender);
        string? natural = FirstExisting(exists,
            $"sound/sfx/{prefix}aq.acm",
            $"sound/sfx/{prefix}aa.acm",
            $"sound/sfx/{prefix}ar.acm",
            $"sound/sfx/{prefix}ao.acm");
        return (natural, null);
    }

    /// <summary>
    /// Impact / pain / dodge / block SFX played at contact (<c>HitFrame</c>).
    /// On hit: weapon impact (<c>wh...</c>) + defender pain (<c>ao</c>/<c>ap</c>).
    /// On miss: defender dodge/evade (<c>an</c>, fallback <c>ao</c> or unarmed whiff).
    /// </summary>
    public static (string? WeaponImpact, string? TargetReaction) AttackImpact(char soundCode, bool secondaryMode, bool hit,
        int? targetPid, int targetGender, int variant, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        int v = (variant & 1) == 0 ? 1 : 2;
        string prefix = CritterPrefix(targetPid, targetGender);
        if (!hit)
        {
            string? evade = IsNonHumanCreature(targetPid)
                ? FirstExisting(exists,
                    $"sound/sfx/{prefix}an.acm",
                    $"sound/sfx/{prefix}aa.acm",
                    $"sound/sfx/{prefix}ao.acm")
                : FirstExisting(exists,
                    $"sound/sfx/{prefix}an.acm",
                    $"sound/sfx/{prefix}ao.acm",
                    "sound/sfx/hmxxxxan.acm");
            return (null, evade);
        }

        string? impact = null;
        if (ValidSoundCode(soundCode, out char sc))
        {
            char mode = secondaryMode ? '2' : '1';
            impact = FirstExisting(exists,
                $"sound/sfx/wh{sc}{mode}fxx{v}.acm",
                $"sound/sfx/wh{sc}{mode}fxx1.acm",
                $"sound/sfx/wh{sc}{mode}xxx{v}.acm",
                $"sound/sfx/wh{sc}{mode}xxx1.acm",
                $"sound/sfx/wh{sc}1fxx{v}.acm",
                $"sound/sfx/wh{sc}1fxx1.acm",
                $"sound/sfx/wh{sc}1xxx{v}.acm",
                $"sound/sfx/wh{sc}1xxx1.acm");
        }
        else
        {
            // Code '1' (wh11fxx1.acm) is Fallout 2's blunt fist/knuckles punch flesh impact (never blade slash '$').
            impact = FirstExisting(exists, "sound/sfx/wh11fxx1.acm", "sound/sfx/wh21fxx1.acm", "sound/sfx/wh$1fxx1.acm");
        }

        string? pain = FirstExisting(exists,
            $"sound/sfx/{prefix}ao.acm",
            $"sound/sfx/{prefix}ap.acm",
            $"sound/sfx/{prefix}aa.acm");
        return (impact, pain);
    }

    /// <summary>Weapon reload sound (<c>wo&lt;sc&gt;1xxx1.acm</c> -> <c>ammo.acm</c>).</summary>
    public static string? WeaponReload(char soundCode, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        if (ValidSoundCode(soundCode, out char sc))
        {
            string? specific = FirstExisting(exists,
                $"sound/sfx/wo{sc}1xxx1.acm",
                $"sound/sfx/wr{sc}1xxx1.acm");
            if (specific != null) return specific;
        }
        return exists(DefaultReload) ? DefaultReload : null;
    }

    /// <summary>Contextual death sound variant for creatures and humans.</summary>
    public static string? CritterDeath(int? pid, int gender, bool heavyOrCritical, int variant, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        string prefix = CritterPrefix(pid, gender);
        string[] suffixes = pid switch
        {
            GiantAntPid => AntDeathSuffixes,
            RadscorpionPid => ScorpionDeathSuffixes,
            LittleGeckoPid or ToughGeckoPid or GoldenGeckoPid or ToughGoldenGeckoPid => GeckoDeathSuffixes,
            BrahminPid or WeakBrahminPid => BrahminDeathSuffixes,
            DogPid => DogDeathSuffixes,
            SporePlantPid => PlantDeathSuffixes,
            RatPid => RatDeathSuffixes,
            MoleRatPid or PigRatPid or ToughPigRatPid or KeengRaatPid => MoleRatDeathSuffixes,
            MrHandyPid => MrHandyDeathSuffixes,
            SentryBotPid => SentryBotDeathSuffixes,
            RepairBotPid => RepairBotDeathSuffixes,
            _ => heavyOrCritical ? HumanHeavyDeathSuffixes : HumanNormalDeathSuffixes
        };

        var candidates = new List<string>(suffixes.Length + 2);
        int start = Math.Abs(variant) % suffixes.Length;
        for (int i = 0; i < suffixes.Length; i++)
            candidates.Add($"sound/sfx/{prefix}{suffixes[(start + i) % suffixes.Length]}.acm");
        if (!IsNonHumanCreature(pid) && heavyOrCritical)
        {
            foreach (string s in HumanNormalDeathSuffixes)
                candidates.Add($"sound/sfx/{prefix}{s}.acm");
        }
        foreach (string path in candidates)
            if (exists(path)) return path;
        return null;
    }

    private static bool ValidSoundCode(char soundCode, out char normalized)
    {
        if (soundCode is >= '!' and <= '~')
        {
            normalized = char.ToLowerInvariant(soundCode);
            return true;
        }
        normalized = ' ';
        return false;
    }

    private static string? FirstExisting(Func<string, bool> exists, params string[] candidates)
    {
        foreach (string path in candidates)
            if (exists(path)) return path;
        return null;
    }
}
