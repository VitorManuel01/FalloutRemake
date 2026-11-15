using System;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Composes the approved HUD digit sprites without changing the established two/three-digit counters.</summary>
public partial class InventoryQuantityDigits : Control
{
    public int Places { get; set; } = 5;
    private HudDigitCounter[] _digits = Array.Empty<HudDigitCounter>();
    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore; _digits = new HudDigitCounter[Math.Clamp(Places, 1, 10)];
        for (int i = 0; i < _digits.Length; i++) { _digits[i] = new HudDigitCounter { DigitCount = 1 }; AddChild(_digits[i]); _digits[i].SetGap(0); }
        Resized += LayoutDigits; LayoutDigits();
    }
    private void LayoutDigits()
    {
        for (int i = 0; i < _digits.Length; i++) { _digits[i].Position = new(Size.X * i / _digits.Length, 0); _digits[i].Size = new(Size.X / _digits.Length, Size.Y); }
    }
    public void SetValue(int value)
    {
        string text = Math.Max(0, value).ToString().PadLeft(_digits.Length, '0'); TooltipText = value.ToString();
        for (int i = 0; i < _digits.Length; i++) _digits[i].SetValue(text[i] - '0');
    }
}
