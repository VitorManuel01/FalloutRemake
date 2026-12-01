using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FalloutRemake.Import;

/// <summary>
/// A party.txt entry (CE partyMembersInit): the Combat Control choices a companion offers. Each set holds the indices of the
/// keys the entry lists, in CE's key orders (<see cref="PartyMemberCatalog"/>): run_away_mode and disposition keep the leading
/// "none" at 0, as CE's tables do, so partyMemberSupports* reads them one past the AI value.
/// </summary>
public sealed record PartyMemberOptions(int Pid, IReadOnlySet<int> AreaAttackModes, IReadOnlySet<int> RunAwayModes, IReadOnlySet<int> BestWeapons,
    IReadOnlySet<int> Distances, IReadOnlySet<int> AttackWho, IReadOnlySet<int> ChemUses, IReadOnlySet<int> Dispositions)
{
    /// <summary>partyMemberSupportsDisposition: disposition 0 (custom) .. 4 (berserk), read at index + 1.</summary>
    public bool SupportsDisposition(int disposition) => disposition is >= 0 and <= 5 && Dispositions.Contains(disposition + 1);
    public bool SupportsAreaAttackMode(int mode) => mode >= 0 && AreaAttackModes.Contains(mode);
    /// <summary>partyMemberSupportsRunAwayMode: run-away mode 0 (coward) .. 5 (never), read at index + 1.</summary>
    public bool SupportsRunAwayMode(int mode) => mode >= 0 && RunAwayModes.Contains(mode + 1);
    public bool SupportsBestWeapon(int weapon) => weapon >= 0 && BestWeapons.Contains(weapon);
    public bool SupportsDistance(int distance) => distance >= 0 && Distances.Contains(distance);
    public bool SupportsAttackWho(int who) => who >= 0 && AttackWho.Contains(who);
    public bool SupportsChemUse(int use) => use >= 0 && ChemUses.Contains(use);
}

public static class PartyMemberCatalog
{
    // CE combat_ai.cc key tables (gAreaAttackModeKeys .. gDispositionKeys).
    public static readonly string[] AreaAttackModeKeys = { "always", "sometimes", "be_sure", "be_careful", "be_absolutely_sure" };
    public static readonly string[] RunAwayModeKeys = { "none", "coward", "finger_hurts", "bleeding", "not_feeling_good", "tourniquet", "never" };
    public static readonly string[] BestWeaponKeys = { "no_pref", "melee", "melee_over_ranged", "ranged_over_melee", "ranged", "unarmed", "unarmed_over_thrown", "random" };
    public static readonly string[] DistanceKeys = { "stay_close", "charge", "snipe", "on_your_own", "stay" };
    public static readonly string[] AttackWhoKeys = { "whomever_attacking_me", "strongest", "weakest", "whomever", "closest" };
    public static readonly string[] ChemUseKeys = { "clean", "stims_when_hurt_little", "stims_when_hurt_lots", "sometimes", "anytime", "always" };
    public static readonly string[] DispositionKeys = { "none", "custom", "coward", "defensive", "aggressive", "berserk" };

    /// <summary>
    /// data/party.txt: CE counts the sections "Party Member 0", "Party Member 1", ... while each has party_member_pid, then
    /// reads the lists of each (strParseStrFromList: comma-separated, trimmed, case-insensitive). A word outside the key
    /// table makes the file invalid here (CE would index the table with -1).
    /// </summary>
    public static IReadOnlyDictionary<int, PartyMemberOptions> Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (string raw in Encoding.Latin1.GetString(bytes).Split('\n'))
        {
            string line = raw.Split(';')[0].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                string name = line[1..^1].Trim();
                if (!sections.TryGetValue(name, out current)) sections[name] = current = new(StringComparer.OrdinalIgnoreCase);
            }
            else if (current != null && line.IndexOf('=') is int eq and > 0) current[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        var members = new Dictionary<int, PartyMemberOptions>();
        for (int index = 0; sections.TryGetValue($"Party Member {index}", out var keys) && keys.TryGetValue("party_member_pid", out string? pidText); index++)
        {
            if (!int.TryParse(pidText, out int pid)) throw new InvalidDataException($"party.txt [Party Member {index}] has no integer pid.");
            IReadOnlySet<int> List(string key, string[] table)
            {
                var set = new HashSet<int>();
                if (!keys.TryGetValue(key, out string? text)) return set;
                foreach (string word in text.Split(',').Select(w => w.Trim()).Where(w => w.Length > 0))
                {
                    int found = Array.FindIndex(table, k => string.Equals(k, word, StringComparison.OrdinalIgnoreCase));
                    if (found < 0) throw new InvalidDataException($"party.txt [Party Member {index}] {key} has the unknown value {word}.");
                    set.Add(found);
                }
                return set;
            }
            members[pid] = new PartyMemberOptions(pid, List("area_attack_mode", AreaAttackModeKeys), List("run_away_mode", RunAwayModeKeys),
                List("best_weapon", BestWeaponKeys), List("distance", DistanceKeys), List("attack_who", AttackWhoKeys),
                List("chem_use", ChemUseKeys), List("disposition", DispositionKeys));
        }
        return members;
    }
}
