using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FalloutRemake.Runtime;

/// <summary>
/// DirectionalCoverEnabled: experimental cover. CompanionsAutomated: party members play their turns with their AI packet
/// (CE combat_ai and the companion's Combat Control) instead of by hand (CMP-001). AutoEndCombat: a fight ends by itself
/// once no foe threatens the dude (not in CE, where the dude ends it; <see cref="WorldSession.AutoEndCombat"/>).
/// </summary>
public sealed record CombatPreferences(bool DirectionalCoverEnabled = false, bool CompanionsAutomated = false, bool AutoEndCombat = false)
{
    public static CombatPreferences Defaults { get; } = new();
}

/// <summary>Local opt-in for experimental rules. Separate from visual settings and campaign save schemas.</summary>
public static class CombatPreferencesFile
{
    private const int MaxBytes = 2048;
    public static CombatPreferences Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is < 1 or > MaxBytes) throw new InvalidDataException("Invalid combat preferences size.");
            var bytes = new byte[(int)file.Length]; file.ReadExactly(bytes);
            if (file.ReadByte() != -1) throw new InvalidDataException("Combat preferences changed during read.");
            return Decode(bytes);
        }
        catch (FileNotFoundException) { return CombatPreferences.Defaults; }
        catch (DirectoryNotFoundException) { return CombatPreferences.Defaults; }
    }
    public static CombatPreferences Decode(byte[] bytes)
    {
        if (bytes.Length is < 1 or > MaxBytes) throw new InvalidDataException("Invalid combat preferences size.");
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            // Version 1: the cover only; version 2 adds the companions-by-AI choice; version 3 the automatic end of a fight.
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("Version", out var version) || !version.TryGetInt32(out int n) || n is not (1 or 2 or 3)
                || root.EnumerateObject().Count() != n + 1
                || !root.TryGetProperty("DirectionalCoverEnabled", out var enabled)
                || enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Unsupported combat preferences schema.");
            if (n == 1) return new(enabled.GetBoolean());
            if (!root.TryGetProperty("CompanionsAutomated", out var automated) || automated.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Unsupported combat preferences schema.");
            if (n == 2) return new(enabled.GetBoolean(), automated.GetBoolean());
            if (!root.TryGetProperty("AutoEndCombat", out var autoEnd) || autoEnd.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Unsupported combat preferences schema.");
            return new(enabled.GetBoolean(), automated.GetBoolean(), autoEnd.GetBoolean());
        }
        catch (JsonException error) { throw new InvalidDataException("Malformed combat preferences JSON.", error); }
        catch (InvalidOperationException error) { throw new InvalidDataException("Invalid combat preferences types.", error); }
    }
    public static void Write(string path, CombatPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        string full = Path.GetFullPath(path), directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"combat-preferences-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new { Version = 3, preferences.DirectionalCoverEnabled, preferences.CompanionsAutomated, preferences.AutoEndCombat }));
            AtomicFileReplacement.Replace(temporary, full);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
