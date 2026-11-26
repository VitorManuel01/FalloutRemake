using System;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Native-ratio source artwork and original pressed/normal button states; no gameplay or item routing.</summary>
public static class ClassicInterfaceSkin
{
    public static void Apply(Window dialog, string role, Rect2? artworkRegion = null)
    {
        if (dialog.HasMeta("classic_skin_applied")) return;
        var sprite = ClassicInterfaceAssets.Get(role);
        if (!artworkRegion.HasValue || artworkRegion.Value.Size != Vector2.Zero)
        {
        var back = new TextureRect { Name = "OriginalInterfaceBackdrop", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = sprite.Texture, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        back.SetMeta("asset_id", sprite.StableId); back.SetMeta("source_pack", sprite.Origin);
        dialog.AddChild(back); dialog.MoveChild(back, 0);
        var black = new ColorRect { Name = "OriginalInterfaceBlack", Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        dialog.AddChild(black); dialog.MoveChild(black, 0);
        void Layout()
        {
            var bounds = artworkRegion ?? new Rect2(0, 0, dialog.Size.X, dialog.Size.Y);
            back.Position = bounds.Position; back.Size = bounds.Size;
            black.Position = bounds.Position; black.Size = bounds.Size;
        }
        dialog.SizeChanged += Layout; Layout();
        }
        var theme = dialog.Theme?.Duplicate() as Theme ?? new Theme();
        theme.SetStylebox("panel", "AcceptDialog", new StyleBoxEmpty());
        theme.SetStylebox("panel", "PopupPanel", new StyleBoxEmpty());
        theme.SetStylebox("panel", "Window", new StyleBoxFlat { BgColor = new Color("111310") });
        theme.SetColor("font_color", "Label", new Color("c8d8b4"));
        foreach (string type in new[] { "Button", "CheckButton", "OptionButton" })
        {
            theme.SetColor("font_color", type, new Color("d8c88e"));
            theme.SetColor("font_hover_color", type, new Color("ffe6a1"));
            theme.SetColor("font_pressed_color", type, new Color("e8ffb8"));
            theme.SetColor("font_disabled_color", type, new Color("74705a"));
        }
        theme.SetStylebox("normal", "Button", ButtonBox(false));
        theme.SetStylebox("pressed", "Button", ButtonBox(true));
        theme.SetStylebox("hover", "Button", ButtonBox(false));
        theme.SetStylebox("disabled", "Button", ButtonBox(false, .45f));

        // Dedicated sleek recessed styles for CheckButton, OptionButton & LineEdit so they never inherit
        // the heavy 33px bronze Button plaque (which caused vertical overlaps in Preferences).
        StyleBoxFlat ToggleBox(string bg, string border) => new()
        {
            BgColor = new Color(bg),
            BorderColor = new Color(border),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
            ContentMarginLeft = 7, ContentMarginRight = 6, ContentMarginTop = 2, ContentMarginBottom = 2
        };
        var emptyFocus = new StyleBoxEmpty();
        theme.SetStylebox("normal", "CheckButton", ToggleBox("141913e8", "3c4230"));
        theme.SetStylebox("hover", "CheckButton", ToggleBox("1e271cf2", "6b724c"));
        theme.SetStylebox("pressed", "CheckButton", ToggleBox("192517f5", "5e7a46"));
        theme.SetStylebox("hover_pressed", "CheckButton", ToggleBox("22301ff8", "7ea25a"));
        theme.SetStylebox("disabled", "CheckButton", ToggleBox("121511aa", "2c3026"));
        theme.SetStylebox("focus", "CheckButton", emptyFocus);

        theme.SetStylebox("normal", "OptionButton", ToggleBox("0d130df5", "54583c"));
        theme.SetStylebox("hover", "OptionButton", ToggleBox("162016fa", "84885a"));
        theme.SetStylebox("pressed", "OptionButton", ToggleBox("101810fa", "9a965a"));
        theme.SetStylebox("disabled", "OptionButton", ToggleBox("0d110daa", "32362a"));
        theme.SetStylebox("focus", "OptionButton", emptyFocus);

        theme.SetStylebox("normal", "LineEdit", ToggleBox("060c06fa", "4b663a"));
        theme.SetStylebox("focus", "LineEdit", ToggleBox("081408ff", "74c852"));
        theme.SetColor("font_color", "LineEdit", ClassicUiFonts.Green);
        theme.SetColor("caret_color", "LineEdit", ClassicUiFonts.Green);

        dialog.Theme = theme; dialog.SetMeta("interface_role", role); dialog.SetMeta("classic_skin_applied", true);
    }
    private static StyleBoxTexture ButtonBox(bool pressed, float opacity = 1)
    {
        return new StyleBoxTexture { Texture = ClassicInterfaceAssets.Get(pressed ? "button.pressed" : "button.normal").Texture,
            TextureMarginLeft = 7, TextureMarginRight = 7, TextureMarginTop = 7, TextureMarginBottom = 7,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 5, ContentMarginBottom = 5,
            ModulateColor = new Color(1, 1, 1, opacity) };
    }
}
