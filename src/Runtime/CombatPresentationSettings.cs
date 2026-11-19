using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FalloutRemake.Runtime;

public enum CombatPresentationPreset { Modern, Classic, Custom }

/// <summary>
/// Presentation pacing preferences for combat animations, camera pan/focus and HUD/turn transitions (backlog #31).
/// Purely visual: combat rules, hit chances, damage and AP costs never read this record.
/// </summary>
public sealed record CombatPresentationSettings(
    CombatPresentationPreset Preset = CombatPresentationPreset.Modern,
    double AnimationSpeed = 1.0,
    double CameraSpeed = 1.0,
    double TransitionScale = 1.0)
{
    public const double MinSpeed = 0.5, MaxSpeed = 2.5, MinTransition = 0.25, MaxTransition = 2.0;

    public static CombatPresentationSettings Defaults { get; } = new();

    public static CombatPresentationSettings FromPreset(CombatPresentationPreset preset) => preset switch
    {
        CombatPresentationPreset.Classic => new(CombatPresentationPreset.Classic, 1.35, 1.25, 0.55),
        CombatPresentationPreset.Modern => new(CombatPresentationPreset.Modern, 1.0, 1.0, 1.0),
        _ => Defaults
    };

    public CombatPresentationSettings Normalized()
    {
        double anim = ClampFinite(AnimationSpeed, MinSpeed, MaxSpeed, 1.0);
        double cam = ClampFinite(CameraSpeed, MinSpeed, MaxSpeed, 1.0);
        double trans = ClampFinite(TransitionScale, MinTransition, MaxTransition, 1.0);
        CombatPresentationPreset preset = Matches(anim, cam, trans, 1.0, 1.0, 1.0) ? CombatPresentationPreset.Modern
            : Matches(anim, cam, trans, 1.35, 1.25, 0.55) ? CombatPresentationPreset.Classic
            : CombatPresentationPreset.Custom;
        return new(preset, Math.Round(anim, 2), Math.Round(cam, 2), Math.Round(trans, 2));
    }

    private static double ClampFinite(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static bool Matches(double a, double b, double c, double ta, double tb, double tc) =>
        Math.Abs(a - ta) < 0.01 && Math.Abs(b - tb) < 0.01 && Math.Abs(c - tc) < 0.01;
}

/// <summary>Atomic local JSON persistence for <see cref="CombatPresentationSettings"/>.</summary>
public static class CombatPresentationSettingsFile
{
    public const int MaxBytes = 2048;

    public static CombatPresentationSettings Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is < 1 or > MaxBytes) throw new InvalidDataException("Invalid combat presentation settings size.");
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (file.ReadByte() != -1) throw new InvalidDataException("Combat presentation settings changed during read.");
            return Decode(bytes);
        }
        catch (FileNotFoundException) { return CombatPresentationSettings.Defaults; }
        catch (DirectoryNotFoundException) { return CombatPresentationSettings.Defaults; }
    }

    public static CombatPresentationSettings Decode(byte[] bytes)
    {
        if (bytes.Length is < 1 or > MaxBytes) throw new InvalidDataException("Invalid combat presentation settings size.");
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            JsonElement root = doc.RootElement;
            string[] names = { "Version", "Preset", "AnimationSpeed", "CameraSpeed", "TransitionScale" };
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != names.Length
                || names.Any(n => !root.TryGetProperty(n, out _))
                || !root.GetProperty("Version").TryGetInt32(out int version) || version != 1)
                throw new InvalidDataException("Unsupported combat presentation settings schema.");

            string? presetText = root.GetProperty("Preset").GetString();
            if (!Enum.TryParse<CombatPresentationPreset>(presetText, ignoreCase: false, out var preset))
                throw new InvalidDataException("Unsupported combat presentation preset.");

            double anim = ReadRange(root.GetProperty("AnimationSpeed"), CombatPresentationSettings.MinSpeed, CombatPresentationSettings.MaxSpeed);
            double cam = ReadRange(root.GetProperty("CameraSpeed"), CombatPresentationSettings.MinSpeed, CombatPresentationSettings.MaxSpeed);
            double trans = ReadRange(root.GetProperty("TransitionScale"), CombatPresentationSettings.MinTransition, CombatPresentationSettings.MaxTransition);

            return new CombatPresentationSettings(preset, anim, cam, trans);
        }
        catch (JsonException error) { throw new InvalidDataException("Malformed combat presentation settings JSON.", error); }
        catch (InvalidOperationException error) { throw new InvalidDataException("Invalid combat presentation settings types.", error); }
    }

    public static void Write(string path, CombatPresentationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        CombatPresentationSettings clean = settings.Normalized();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1,
            Preset = clean.Preset.ToString(),
            clean.AnimationSpeed,
            clean.CameraSpeed,
            clean.TransitionScale
        }, new JsonSerializerOptions { WriteIndented = true });

        string full = Path.GetFullPath(path), directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"combat-presentation-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            AtomicFileReplacement.Replace(temporary, full);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static double ReadRange(JsonElement element, double min, double max)
    {
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out double value)
            || !double.IsFinite(value) || value < min || value > max)
            throw new InvalidDataException("Combat presentation numeric setting is out of range.");
        return value;
    }
}
