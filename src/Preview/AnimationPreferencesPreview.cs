using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // Bloco F: animation choices of the player (only the Wasteland Spears test swap so far), kept apart from the
    // checkpoint and the visual preferences. Scripted checks never read it, so they always see the default clips.
    private sealed record AnimationPreferences(bool WastelandSpearAttacks = false, bool Fo4CombatSounds = true);
    /// <summary>Bloco F audio review: combat sounds from the curated Fallout 4 set (on by default in play, off in scripted checks).</summary>
    private bool Fo4CombatSoundsOn { get; set; }
    private bool _wastelandSpearsArgument;
    private string AnimationPreferencesPath => ProjectSettings.GlobalizePath("res://.local/animation-preferences.json");

    private void RestoreAnimationPreferences()
    {
        AnimationPreferences saved = new(Fo4CombatSounds: !_test);
        if (!_test)
            try
            {
                if (File.Exists(AnimationPreferencesPath))
                    saved = JsonSerializer.Deserialize<AnimationPreferences>(File.ReadAllText(AnimationPreferencesPath)) ?? saved;
            }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
            { GD.Print("ANIMATION_PREFERENCES_UNAVAILABLE: " + error.Message); }
        Fo4CombatSoundsOn = saved.Fo4CombatSounds;
        SetWastelandSpearAttacks(_wastelandSpearsArgument || saved.WastelandSpearAttacks);
    }

    private void ChangeWastelandSpearAttacks(bool on)
    {
        SetWastelandSpearAttacks(on);
        NavigationStatus(on ? "Ataques de lança: Wasteland Spears (teste)" : "Ataques de lança: originais");
        SaveAnimationPreferences();
    }

    private void ChangeFo4CombatSounds(bool on)
    {
        Fo4CombatSoundsOn = on;
        NavigationStatus(on ? "Sons de combate: Fallout 4" : "Sons de combate: Fallout 2 (clássicos)");
        SaveAnimationPreferences();
    }

    private void SaveAnimationPreferences()
    {
        if (_test) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AnimationPreferencesPath)!);
            File.WriteAllText(AnimationPreferencesPath, JsonSerializer.Serialize(new AnimationPreferences(WastelandSpearAttacks, Fo4CombatSoundsOn)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { GD.Print("ANIMATION_PREFERENCES_SAVE_FAILED: " + error.Message); }
    }
}
