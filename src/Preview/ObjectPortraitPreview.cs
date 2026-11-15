using System;
using System.IO;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private Texture2D? ObjectPortraitTexture(int fid, int rotation)
    {
        if (_artLists == null) return null;
        string folder = ((fid >> 24) & 15) switch { 0 => "items", 2 => "scenery", _ => "" };
        if (folder.Length == 0) return null;
        try
        {
            string name = _artLists.ListEntry($"art/{folder}/{folder}.lst", fid & 0xFFF, ".frm");
            var source = _artLists.Read($"art/{folder}/{name}"); var palette = _artLists.Read("color.pal");
            string key = $"object:{fid}:{rotation}:{ResourceIdentity.From(source).Sha256}:{ResourceIdentity.From(palette).Sha256}";
            if (_itemTextures.TryGetValue(key, out var cached)) return cached;
            if (_itemTextures.Count >= 512) return null;
            var art = ObjectPortraitArt.Decode(source, palette, rotation);
            using var image = Image.CreateFromData(art.Width, art.Height, false, Image.Format.Rgba8, art.Rgba.ToArray());
            var texture = _resources.Own(ImageTexture.CreateFromImage(image));
            texture.SetMeta("object_fid", fid); texture.SetMeta("frame_index", art.Frame); texture.SetMeta("direction", art.Direction);
            texture.SetMeta("source_resource", source.Path); texture.SetMeta("source_archive", source.Source);
            texture.SetMeta("source_hash", art.Source.Sha256); texture.SetMeta("palette_hash", art.Palette.Sha256);
            texture.SetMeta("upscale_key", $"object:{fid}:direction:{art.Direction}:frame:{art.Frame}");
            texture.SetMeta("logical_size", new Vector2(art.Width, art.Height)); _itemTextures.Add(key, texture); return texture;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { GD.Print($"OBJECT_PORTRAIT_UNAVAILABLE: {fid} · {error.Message}"); return null; }
    }
}
