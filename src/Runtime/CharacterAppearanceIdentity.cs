using System;
using System.Collections.Generic;
using System.IO;

namespace FalloutRemake.Runtime;

/// <summary>Approved cosmetic IDs only. Asset paths and the Godot presentation catalogue stay outside the domain.</summary>
public static class CharacterAppearanceIdentity
{
    private static readonly IReadOnlyDictionary<string, int> Genders = Build();

    private static IReadOnlyDictionary<string, int> Build()
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal)
            { ["narg-fo4"] = 0, ["mingan-fo4"] = 0, ["chitsa-fo4"] = 1 };
        foreach (int preset in new[] { 1, 2, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 })
            result.Add("chosen-one-presetmale" + preset, 0);
        foreach (int preset in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 13, 14, 15, 16, 17 })
            result.Add("chosen-one-presetfemale" + preset, 1);
        return result;
    }

    public static bool MatchesGender(string id, int gender) => Genders.TryGetValue(id, out int expected) && gender == expected;

    internal static void Validate(string? id, CharacterKind kind, int gender, string? premade)
    {
        if (id == null) return; // Saves written before appearance selection retain their established fallback.
        if (!MatchesGender(id, gender) || kind == CharacterKind.TestNeutral)
            throw new InvalidDataException("Character appearance is unknown or incompatible with the character.");
        if (kind == CharacterKind.Premade)
        {
            string? expected = premade?.Replace('\\', '/').ToLowerInvariant() switch
            {
                "premade/combat.gcd" => "narg-fo4",
                "premade/stealth.gcd" => "mingan-fo4",
                "premade/diplomat.gcd" => "chitsa-fo4",
                _ => null
            };
            if (id != expected) throw new InvalidDataException("Premade appearance differs from its original identity.");
        }
        else if (kind is not (CharacterKind.Created or CharacterKind.Draft))
            throw new InvalidDataException("Character appearance kind is unknown.");
    }
}
