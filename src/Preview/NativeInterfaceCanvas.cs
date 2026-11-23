using System;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Original logical coordinates remain unchanged when a source sprite is replaced by an upscale.</summary>
public partial class NativeInterfaceCanvas : Control
{
    public string Role { get; set; } = "menu";
    /// <summary>Native source strips, stacked vertically without stretching (e.g. HRP's modular menu plates).</summary>
    public Rect2[]? ArtworkRegions { get; set; }
    public Vector2 ArtworkPadding { get; set; }
    public string? FrameRole { get; set; }
    public Vector2? LayoutSizeOverride { get; set; }
    public Func<Rect2>? AvailableRegion { get; set; }
    public Vector2 NativeSize { get; private set; }
    public event Action? LayoutChanged;
    private OriginalUiSprite _source = null!;
    private ColorRect _base = null!;
    public override void _Ready()
    {
        _source = ClassicInterfaceAssets.Get(Role); NativeSize = ArtworkRegions == null ? _source.NativeSize
            : new Vector2(ArtworkRegions.Max(r => r.Size.X), ArtworkRegions.Sum(r => r.Size.Y)); NativeSize += ArtworkPadding * 2; Size = NativeSize;
        if (LayoutSizeOverride.HasValue) { NativeSize = LayoutSizeOverride.Value; Size = NativeSize; }
        MouseFilter = MouseFilterEnum.Ignore;
        _base = new ColorRect { Color = Colors.Black, Size = NativeSize, MouseFilter = MouseFilterEnum.Ignore }; AddChild(_base);
        if (FrameRole != null)
        {
            var frameSource = ClassicInterfaceAssets.Get(FrameRole);
            var frame = new NinePatchRect { Name = "NativeOuterFrame", Texture = frameSource.Texture, Size = NativeSize,
                PatchMarginLeft = 8, PatchMarginRight = 8, PatchMarginTop = 8, PatchMarginBottom = 8,
                TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore };
            frame.SetMeta("asset_id", frameSource.StableId); AddChild(frame);
        }
        float y = 0;
        foreach (Rect2 region in ArtworkRegions ?? new[] { new Rect2(Vector2.Zero, _source.NativeSize) })
        {
            Vector2 ratio = _source.Texture.GetSize() / _source.NativeSize;
            var texture = new AtlasTexture { Atlas = _source.Texture, Region = new(region.Position * ratio, region.Size * ratio), FilterClip = true };
            var artwork = new TextureRect { Name = "NativeArtwork", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                Texture = texture, Position = ArtworkPadding + new Vector2(0, y), Size = region.Size, StretchMode = TextureRect.StretchModeEnum.Scale,
                TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore };
            artwork.SetMeta("asset_id", _source.StableId); artwork.SetMeta("interface_role", Role); artwork.SetMeta("native_region", region); AddChild(artwork); y += region.Size.Y;
        }
        if (GetParent() is Window window) { window.SizeChanged += FitWindow; FitWindow(); }
    }
    public void FitWindow()
    {
        if (GetParent() is not Window window || NativeSize.X <= 0) return;
        Rect2 bounds = AvailableRegion?.Invoke() ?? new Rect2(0, 0, window.Size.X, window.Size.Y);
        float scale = Math.Min(bounds.Size.X / NativeSize.X, bounds.Size.Y / NativeSize.Y);
        Vector2 position = bounds.Position + (bounds.Size - NativeSize * scale) / 2;
        Vector2 desiredScale = Vector2.One * scale;
        bool changed = Scale != desiredScale || Position != position || Size != NativeSize;
        if (changed)
        {
            Scale = desiredScale; Position = position; Size = NativeSize;
            LayoutChanged?.Invoke();
        }
    }
    public void SetLogicalSize(Vector2 size)
    {
        NativeSize = size; Size = size; _base.Size = size; FitWindow();
    }
    // AcceptDialog arranges direct Control children after popup and theme changes.
    // Restore native coordinates after that pass as well as on explicit resize.
    public override void _Process(double delta) => FitWindow();
    public Label Label(string name, string text, Rect2 rect, int font = 9, Color? color = null)
    {
        var label = new Label { Name = name, Text = text, Position = rect.Position, Size = rect.Size, ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        ClassicUiFonts.Apply(label); label.AddThemeFontSizeOverride("font_size", font); label.AddThemeColorOverride("font_color", color ?? ClassicUiFonts.Green);
        AddChild(label); label.Size = rect.Size; label.ClipContents = true; return label;
    }
    public RichTextLabel Monitor(string name, string text, Rect2 rect, int font = 12)
    {
        var monitor = new RichTextLabel { Name = name, Text = text, Position = rect.Position, Size = rect.Size,
            ScrollFollowing = false, BbcodeEnabled = false, SelectionEnabled = true };
        ClassicUiFonts.Apply(monitor); monitor.AddThemeFontSizeOverride("normal_font_size", font); monitor.AddThemeColorOverride("default_color", ClassicUiFonts.Green);
        AddChild(monitor); return monitor;
    }
    public ColorRect Cover(Rect2 rect)
    {
        var cover = new ColorRect { Color = new("050e05"), Position = rect.Position, Size = rect.Size, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(cover); return cover;
    }
    public Panel RecessedPanel(string name, Rect2 rect, string bg = "141913eb", string border = "4a4d36")
    {
        var panel = new Panel { Name = name, Position = rect.Position, Size = rect.Size, MouseFilter = MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(bg),
            BorderColor = new Color(border),
            BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2
        });
        AddChild(panel); return panel;
    }
    public HudDigitCounter Counter(string name, Rect2 rect, int value, int digits = 3)
    {
        var counter = new HudDigitCounter { Name = name, DigitCount = digits, Position = rect.Position, Size = rect.Size };
        counter.SetMeta("source_pack", "modernized-use-this");
        counter.SetMeta("source_manifest", "res://ui/hud25d/selected/sources.json");
        AddChild(counter); counter.SetGap(0); counter.SetValue(value); return counter;
    }
    public Label Stencil(string name, string text, Rect2 rect, bool centered = true)
    {
        var label = Label(name, text, rect, ClassicUiFonts.NativeSize(103), ClassicUiFonts.Gold);
        ClassicUiFonts.Apply(label, 103); label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        label.VerticalAlignment = VerticalAlignment.Center; label.Size = rect.Size;
        return label;
    }
    public MechanicalHudButton StencilledHotspotButton(string name, Rect2 rect, string text, Action action, bool enabled = true, Vector2? redButtonPosition = null, int fontId = 103)
    {
        var button = Hotspot(name, rect, text, action, enabled);
        button.MoveOnPress = false; button.TintOnPress = false;
        var normal = ClassicInterfaceAssets.Get("button.red.normal"); var pressed = ClassicInterfaceAssets.Get("button.red.pressed");
        var red = new TextureRect { Name = "OriginalRedButton", Texture = normal.Texture, Position = redButtonPosition ?? new(4, 4), Size = normal.NativeSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore };
        red.SetMeta("asset_id", normal.StableId); red.SetMeta("pressed_asset_id", pressed.StableId); button.AddChild(red);
        button.ButtonDown += () => red.Texture = pressed.Texture;
        button.ButtonUp += () => red.Texture = normal.Texture;
        button.MouseExited += () => { if (!Input.IsMouseButtonPressed(MouseButton.Left)) red.Texture = normal.Texture; };
        button.FocusExited += () => red.Texture = normal.Texture;
        Label label;
        if (fontId == 103)
            label = Stencil(name + "Caption", text.ToUpperInvariant(), new(20, 0, Math.Max(1, rect.Size.X - 22), rect.Size.Y));
        else
        {
            label = Label(name + "Caption", text.ToUpperInvariant(), new(20, 0, Math.Max(1, rect.Size.X - 22), rect.Size.Y), ClassicUiFonts.NativeSize(fontId), ClassicUiFonts.Gold);
            ClassicUiFonts.Apply(label, fontId); label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.HorizontalAlignment = HorizontalAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
        }
        label.Reparent(button, false); label.Position = new(20, 0);
        button.ButtonDown += () => label.AddThemeColorOverride("font_color", ClassicUiFonts.PressedGold);
        button.ButtonUp += () => label.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        return button;
    }
    public MechanicalHudButton Button(string name, string text, Rect2 rect, Action action, bool enabled = true,
        string normalRole = "button.normal", string pressedRole = "button.pressed", string hint = "", int fontId = 103)
    {
        var normal = ClassicInterfaceAssets.Get(normalRole); var pressed = ClassicInterfaceAssets.Get(pressedRole);
        var button = new MechanicalHudButton { Name = name, IgnoreTextureSize = true, TextureNormal = normal.Texture,
            TexturePressed = pressed.Texture, Position = rect.Position, Size = rect.Size,
            StretchMode = TextureButton.StretchModeEnum.Scale, Disabled = !enabled, TooltipText = hint,
            MouseDefaultCursorShape = CursorShape.PointingHand, FocusMode = FocusModeEnum.None, TextureFilter = TextureFilterEnum.Nearest };
        button.SetMeta("asset_id", normal.StableId); button.SetMeta("pressed_asset_id", pressed.StableId);
        button.Modulate = enabled ? Colors.White : new Color(.7f, .7f, .7f);
        AddChild(button); button.Pressed += () => { if (!button.Disabled) action(); };
        var label = new Label { Text = fontId == 103 ? text.ToUpperInvariant() : text, Size = rect.Size, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
        ClassicUiFonts.Apply(label, fontId); label.AddThemeColorOverride("font_color", ClassicUiFonts.Gold); button.AddChild(label);
        label.Size = rect.Size;
        button.ButtonDown += () => label.AddThemeColorOverride("font_color", ClassicUiFonts.PressedGold);
        button.ButtonUp += () => label.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        return button;
    }
    public MechanicalHudButton Hotspot(string name, Rect2 rect, string hint, Action action, bool enabled = true)
    {
        Vector2 ratio = _source.Texture.GetSize() / _source.NativeSize;
        var atlas = new AtlasTexture { Atlas = _source.Texture, Region = new(rect.Position * ratio, rect.Size * ratio), FilterClip = true };
        var button = new MechanicalHudButton { Name = name, IgnoreTextureSize = true, TextureNormal = atlas,
            Position = rect.Position, Size = rect.Size, StretchMode = TextureButton.StretchModeEnum.Scale,
            Disabled = !enabled, TooltipText = hint, MouseDefaultCursorShape = CursorShape.PointingHand, FocusMode = FocusModeEnum.None, TextureFilter = TextureFilterEnum.Nearest };
        button.SetMeta("asset_id", _source.StableId); button.SetMeta("native_region", rect);
        if (!enabled) button.Modulate = new(.45f, .45f, .45f);
        AddChild(button); button.Pressed += () => { if (!button.Disabled) action(); }; return button;
    }
}
