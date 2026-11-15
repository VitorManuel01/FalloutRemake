using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public sealed record CharacterAppearance(string Id, string Label, string Status, int Gender,
    string? Premade = null, string? Model = null, string? Portrait = null, int[]? PortraitRegion = null)
{
    public bool Ready => Status == "ready" && Model != null;
}

/// <summary>Presentation identities use original GCD paths, never editable character names.</summary>
public static class CharacterAppearanceCatalog
{
    public const string ManifestPath = "res://ui/characters/appearances.json";
    private static CharacterAppearance[]? _all;
    public static IReadOnlyList<CharacterAppearance> All => _all ??= JsonSerializer.Deserialize<Manifest>(
        Godot.FileAccess.GetFileAsString(ManifestPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Appearances;
    private sealed record Manifest(CharacterAppearance[] Appearances);
    public static CharacterAppearance Default => All.First(a => a.Id == "narg-fo4");
    public static CharacterAppearance For(PlayerCharacter? character) => All.FirstOrDefault(a => a.Ready && a.Id == character?.AppearanceId)
        ?? All.FirstOrDefault(a => a.Premade != null
        && string.Equals(a.Premade, character?.Premade?.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) ?? Default;
    public static CharacterAppearance? Named(string name) => All.FirstOrDefault(a => a.Premade != null && a.Label.Equals(name, StringComparison.OrdinalIgnoreCase));
    public static CharacterAppearance[] Custom(int gender) => All.Where(a => a.Premade == null && a.Gender == gender && a.Ready).ToArray();
}
