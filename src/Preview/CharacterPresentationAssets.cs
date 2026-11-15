using System;
using System.Collections.Generic;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>User portraits and approved world appearances share one provenance catalog.</summary>
public static class CharacterPresentationAssets
{
    public const string ModelPath = "res://Assets/Characters/Narg.glb";
    public const string ManifestPath = CharacterAppearanceCatalog.ManifestPath;
    private static readonly Dictionary<string, Texture2D> Faces = new();
    public static Texture2D? Portrait(string name)
    {
        if (CharacterAppearanceCatalog.Named(name) is not { Portrait: { } path, PortraitRegion: { Length: 4 } r }) return null;
        if (!Faces.TryGetValue(path, out var image)) Faces[path] = image = GD.Load<Texture2D>(path);
        return new AtlasTexture { Atlas = image, Region = new(r[0], r[1], r[2], r[3]), FilterClip = true };
    }
    public static Rect2 PortraitRect(string name) => new(29, 31, 584, 247);
    public static void Release() { foreach (var face in Faces.Values) face.Dispose(); Faces.Clear(); }
}
