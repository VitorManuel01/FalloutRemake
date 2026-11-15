using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Original AAF glyphs and native metrics, converted without changing the installed game files.</summary>
public static class ClassicUiFonts
{
    private static readonly Dictionary<int, FontFile> Fonts = new();
    private static readonly Dictionary<int, JsonElement> Metadata = new();
    private static bool _loaded;
    // CE colorTable[18979], colorTable[14723] and colorTable[992], resolved through the verified color.pal.
    public static readonly Color Gold = new("907824"), PressedGold = new("7c6818"), Green = new("3cf800");

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        using var json = JsonDocument.Parse(FileAccess.GetFileAsString("res://ui/classic/fonts/manifest.json"));
        foreach (var font in json.RootElement.GetProperty("fonts").EnumerateArray()) Metadata.Add(font.GetProperty("ceFontId").GetInt32(), font.Clone());
        _loaded = true;
    }
    public static FontFile Get(int fontId = 101)
    {
        EnsureLoaded();
        if (!Metadata.TryGetValue(fontId, out var info)) throw new ArgumentOutOfRangeException(nameof(fontId), "Original AAF font ID must be 100..104.");
        if (!Fonts.TryGetValue(fontId, out var font))
        {
            int size = info.GetProperty("nativeFontSize").GetInt32();
            font = new FontFile { FixedSize = size, Antialiasing = TextServer.FontAntialiasing.None,
                SubpixelPositioning = TextServer.SubpixelPositioning.Disabled, AllowSystemFallback = false };
            font.SetCacheAscent(0, size, size);
            font.SetCacheDescent(0, size, info.GetProperty("lineSpacing").GetInt32());
            var cacheSize = new Vector2I(size, 0);
            string path = info.GetProperty("atlas").GetProperty("path").GetString()!;
            using var image = new Image();
            if (image.LoadPngFromBuffer(FileAccess.GetFileAsBytes(path)) != Error.Ok)
                throw new InvalidOperationException("Original font atlas cannot be decoded: " + path);
            font.SetTextureImage(0, cacheSize, 0, image);
            JsonElement glyphs = info.GetProperty("glyphs");
            foreach (var character in info.GetProperty("characters").EnumerateArray())
            {
                int code = character.GetProperty("codepoint").GetInt32();
                var glyph = glyphs[character.GetProperty("sourceByte").GetInt32()];
                var rect = glyph.GetProperty("atlasRect");
                int width = glyph.GetProperty("width").GetInt32(), height = glyph.GetProperty("height").GetInt32();
                font.SetGlyphAdvance(0, size, code, new Vector2(glyph.GetProperty("xAdvance").GetInt32(), 0));
                font.SetGlyphOffset(0, cacheSize, code, new Vector2(0, -height));
                font.SetGlyphSize(0, cacheSize, code, new Vector2(width, height));
                font.SetGlyphUVRect(0, cacheSize, code, new Rect2(rect[0].GetInt32(), rect[1].GetInt32(), width, height));
                font.SetGlyphTextureIdx(0, cacheSize, code, 0);
            }
            Fonts.Add(fontId, font);
        }
        return font;
    }
    public static int NativeSize(int fontId = 101)
    {
        EnsureLoaded(); return Metadata[fontId].GetProperty("nativeFontSize").GetInt32();
    }
    public static int LineHeight(int fontId = 101)
    {
        EnsureLoaded(); return Metadata[fontId].GetProperty("lineHeight").GetInt32();
    }
    public static JsonElement Source(int fontId = 101) { EnsureLoaded(); return Metadata[fontId]; }
    public static void Apply(Control control, int fontId = 101)
    {
        FontFile font = Get(fontId); int size = NativeSize(fontId);
        control.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        control.AddThemeFontOverride("font", font); control.AddThemeFontSizeOverride("font_size", size);
        if (control is RichTextLabel)
            foreach (string variant in new[] { "normal", "bold", "italics", "bold_italics", "mono" })
            {
                control.AddThemeFontOverride(variant + "_font", font);
                control.AddThemeFontSizeOverride(variant + "_font_size", size);
            }
        control.SetMeta("font_asset_id", "vanilla:font" + (fontId - 100) + ".aaf");
    }
    public static void Release()
    {
        foreach (var font in Fonts.Values) font.Dispose();
        Fonts.Clear(); Metadata.Clear(); _loaded = false;
    }
}
