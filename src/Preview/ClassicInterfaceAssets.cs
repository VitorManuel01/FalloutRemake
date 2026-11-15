using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace FalloutRemake.Preview;

public sealed record OriginalUiSprite(Texture2D Texture, Vector2 NativeSize, string StableId, string Origin);

/// <summary>Explicit asset bindings: modern HUD remains separate, HRP has priority, vanilla fills documented gaps.</summary>
public static class ClassicInterfaceAssets
{
    private sealed record Asset(JsonElement Data, string Origin);
    private static readonly Dictionary<string, Asset> Assets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Texture2D> Textures = new(StringComparer.OrdinalIgnoreCase);
    private static JsonElement _roles, _overrides;
    private static bool _loaded;
    public static IEnumerable<string> AssetIds { get { EnsureLoaded(); return Assets.Keys; } }
    private static JsonElement Read(string path)
    {
        using var json = JsonDocument.Parse(FileAccess.GetFileAsString(path));
        return json.RootElement.Clone();
    }
    private static void EnsureLoaded()
    {
        if (_loaded) return;
        foreach (string pack in new[] { "hrp", "classic", "classic-cards", "classic-portraits" })
        {
            var manifest = Read($"res://ui/{pack}/manifest.json");
            string prefix = pack == "hrp" ? "hrp" : "vanilla";
            foreach (JsonElement asset in manifest.GetProperty("assets").EnumerateArray())
            {
                string source = asset.GetProperty("sourceResource").GetString()!;
                string id = asset.TryGetProperty("stableId", out var stable) ? stable.GetString()! : prefix + ":" + source[..^4];
                Assets.Add(id, new(asset.Clone(), prefix == "hrp" ? "HRP 4.1.8" : "Fallout 2 vanilla"));
            }
        }
        _roles = Read("res://ui/interface-library/catalog.json").GetProperty("roles");
        _overrides = Read("res://ui/interface-library/overrides.json").GetProperty("replacements");
        _loaded = true;
    }
    public static OriginalUiSprite Get(string role) { EnsureLoaded(); return GetAsset(_roles.GetProperty(role).GetProperty("asset").GetString()!); }
    public static OriginalUiSprite GetAsset(string stableId, int frame = 0)
    {
        EnsureLoaded();
        if (!Assets.TryGetValue(stableId, out var asset)) throw new InvalidOperationException("UI asset is not registered: " + stableId);
        JsonElement frames = asset.Data.GetProperty("directions")[0].GetProperty("frames");
        JsonElement image = frames[Math.Clamp(frame, 0, frames.GetArrayLength() - 1)].GetProperty("image");
        string originalPath = image.GetProperty("png").GetString()!;
        string path = originalPath;
        string imageId = image.GetProperty("stableId").GetString()!;
        if (_overrides.TryGetProperty(imageId, out var replacement) || (frame == 0 && _overrides.TryGetProperty(stableId, out replacement)))
        {
            string candidate = replacement.ValueKind == JsonValueKind.String ? replacement.GetString()! : replacement.GetProperty("path").GetString()!;
            if (!candidate.StartsWith("res://", StringComparison.Ordinal) || !ResourceLoader.Exists(candidate))
                throw new InvalidOperationException("Registered UI replacement is unavailable: " + candidate);
            path = candidate;
        }
        if (!Textures.TryGetValue(path, out var texture)) Textures.Add(path, texture = GD.Load<Texture2D>(path));
        return new(texture, new(image.GetProperty("width").GetInt32(), image.GetProperty("height").GetInt32()), stableId,
            asset.Origin + " / " + asset.Data.GetProperty("sourceResource").GetString());
    }
    public static JsonElement Metadata(string stableId) { EnsureLoaded(); return Assets[stableId].Data; }
    public static void Release()
    {
        foreach (Texture2D texture in Textures.Values.Distinct()) texture.Dispose();
        Textures.Clear(); Assets.Clear(); _loaded = false;
    }
}
