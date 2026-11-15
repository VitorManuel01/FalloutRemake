using Godot;

namespace FalloutRemake.Preview;

/// <summary>All coordinates are local art pixels. PNG files remain untouched; chassis regions are runtime atlases.</summary>
[GlobalClass]
public partial class ModularHudLayout : Resource
{
    [Export] public Vector2 ReferenceSize { get; set; } = new(2172, 400);
    [Export] public Rect2 ChassisSourceRegion { get; set; } = new(0, 150, 2172, 400);
    [Export(PropertyHint.Range, ".08,.25,.005")] public float ScreenHeightFraction { get; set; } = .145f;
    [Export(PropertyHint.Range, ".5,1.8,.05")] public float DefaultUserScale { get; set; } = 1;
    [Export] public Vector2 ScreenOffset { get; set; } = new(0, -4);
    [Export] public bool DefaultExpanded { get; set; } = true;
    [Export] public float ChassisLeftWidth { get; set; } = 310;
    [Export] public float ChassisStretchWidth { get; set; } = 120;
    [Export] public float ExpandedLogWidth { get; set; } = 850;
    [Export] public Rect2 LogText { get; set; } = new(98, 119, 476, 192);
    [Export] public int LogFontSize { get; set; } = 30;
    [Export] public Rect2 InventoryButton { get; set; } = new(663, 159, 106, 68);
    [Export] public Rect2 MenuButton { get; set; } = new(660, 253, 109, 113);
    [Export] public Rect2 WeaponModeButton { get; set; } = new(676, 46, 76, 75);
    [Export] public Rect2 RightRedButton { get; set; } = new(1773, 46, 76, 75);
    [Export] public Rect2 SkilldexButton { get; set; } = new(1870, 34, 276, 91);
    [Export] public Rect2 MapButton { get; set; } = new(1785, 160, 122, 54);
    [Export] public Rect2 CharacterButton { get; set; } = new(1784, 234, 124, 57);
    [Export] public Rect2 PipButton { get; set; } = new(1784, 310, 125, 58);
    [Export] public Rect2 AttackPanel { get; set; } = new(838, 130, 675, 232);
    [Export] public Rect2 AttackName { get; set; } = new(860, 138, 590, 58);
    [Export] public Rect2 AttackDetails { get; set; } = new(850, 218, 600, 45);
    [Export] public Rect2 AttackCost { get; set; } = new(840, 305, 620, 44);
    [Export] public Vector2 ApOrigin { get; set; } = new(967, 66);
    [Export] public Vector2 ApSize { get; set; } = new(36, 36);
    [Export] public float ApSpacing { get; set; } = 39;
    [Export] public Rect2 HitPoints { get; set; } = new(1599, 165, 115, 52);
    [Export] public Rect2 ArmorClass { get; set; } = new(1599, 297, 115, 52);
    [Export] public float DigitGap { get; set; } = 1;
    [Export] public Rect2 Hatch { get; set; } = new(1927, 136, 228, 229);
    [Export] public Rect2 BeltLeft { get; set; } = new(-297, 105, 300, 211);
    [Export] public Rect2 BeltRight { get; set; } = new(2170, 98, 572, 226);
    [Export] public bool CrtEffect { get; set; }
}
