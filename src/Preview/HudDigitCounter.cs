using System;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Independent approved digit sprites; the optional minus occupies the first position.</summary>
public partial class HudDigitCounter : Control
{
    private readonly TextureRect[] _digits = new TextureRect[3];
    private readonly Texture2D[] _textures = new Texture2D[10];
    private ColorRect _minus = null!;
    private float _gap = 1;
    /// <summary>Two places for SPECIAL, three for HUD/Skilldex. Uses the same approved PNGs.</summary>
    public int DigitCount { get; set; } = 3;
    public int Value { get; private set; } = int.MinValue;
    public string DisplayText { get; private set; } = "000";
    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        for (int i = 0; i < 10; i++)
        {
            var source = GD.Load<Texture2D>($"res://ui/hud25d/selected/counters/contador_{i}_USE_THIS.png");
            _textures[i] = i == 5 ? new AtlasTexture { Atlas = source, Region = new Rect2(209, 0, 837, 1254) } : source;
        }
        for (int i = 0; i < 3; i++)
        {
            _digits[i] = new TextureRect { Name = $"HudDigit{i}", Texture = _textures[0], MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
            AddChild(_digits[i]);
        }
        _minus = new ColorRect { Name = "MinusSign", Color = new("cebea4"), MouseFilter = MouseFilterEnum.Ignore, Visible = false }; AddChild(_minus);
        Resized += LayoutDigits; LayoutDigits();
    }
    public void SetGap(float gap) { _gap = Math.Max(0, gap); if (IsNodeReady()) LayoutDigits(); }
    private void LayoutDigits()
    {
        int count = Math.Clamp(DigitCount, 1, 3);
        float width = (Size.X - (count - 1) * _gap) / count;
        for (int i = 0; i < 3; i++) { _digits[i].Position = new(i * (width + _gap), 0); _digits[i].Size = new(width, Size.Y); }
        _minus.Position = new(width * .22f, Size.Y * .48f); _minus.Size = new(width * .56f, Math.Max(2, Size.Y * .065f));
    }
    public void SetValue(int value)
    {
        if (Value == value) return;
        Value = value;
        int count = Math.Clamp(DigitCount, 1, 3), limit = (int)Math.Pow(10, count);
        int clamped = Math.Clamp(value, -(limit / 10 - 1), limit - 1);
        DisplayText = clamped < 0 ? "-" + Math.Abs(clamped).ToString("D" + (count - 1)) : clamped.ToString("D" + count);
        TooltipText = value.ToString();
        for (int i = 0; i < 3; i++) { _digits[i].Visible = i < count && DisplayText[i] != '-'; if (_digits[i].Visible) _digits[i].Texture = _textures[DisplayText[i] - '0']; }
        _minus.Visible = clamped < 0;
    }
}
