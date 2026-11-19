using System;
using System.Collections.Generic;
using Godot;

namespace FalloutRemake.Preview;

public static class InventoryDragData
{
    public static Variant Create(string context, string source, string key) => new Godot.Collections.Dictionary
        { ["context"] = context, ["source"] = source, ["key"] = key };
    public static bool Read(Variant data, string context, out string source, out string key)
    {
        source = key = "";
        if (data.VariantType != Variant.Type.Dictionary) return false;
        var values = data.AsGodotDictionary();
        if (!values.TryGetValue("context", out var c) || c.VariantType != Variant.Type.String || c.AsString() != context
            || !values.TryGetValue("source", out var s) || s.VariantType != Variant.Type.String
            || !values.TryGetValue("key", out var k) || k.VariantType != Variant.Type.String) return false;
        source = s.AsString(); key = k.AsString(); return true;
    }
}

/// <summary>Native Godot drag lifecycle; the source remains unchanged until a validated drop commits.</summary>
public partial class InventoryDragSurface : Control
{
    public Func<Variant>? DragData;
    public Func<Variant, bool>? Accepts;
    public Action<Variant>? Dropped;
    public Action? Selected;
    /// <summary>Right button on the item: the original inventory's action menu (look / use / drop / cancel), at the screen point.</summary>
    public Action<Vector2>? ActionMenu;
    public Texture2D? Icon;
    public override void _Ready() { MouseFilter = MouseFilterEnum.Stop; MouseDefaultCursorShape = CursorShape.PointingHand; }
    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Selected?.Invoke();
        else if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } right && ActionMenu != null)
        { Selected?.Invoke(); ActionMenu(right.GlobalPosition); AcceptEvent(); }
    }
    public override Variant _GetDragData(Vector2 position)
    {
        Variant data = DragData?.Invoke() ?? default;
        if (data.VariantType == Variant.Type.Nil) return data;
        if (Icon != null)
        {
            var preview = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, Texture = Icon,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new(112, 74), Size = new(112, 74),
                MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.Nearest };
            SetDragPreview(preview);
        }
        return data;
    }
    public override bool _CanDropData(Vector2 position, Variant data) => Accepts?.Invoke(data) == true;
    public override void _DropData(Vector2 position, Variant data) { if (Accepts?.Invoke(data) == true) Dropped?.Invoke(data); }
}

public sealed record InventorySpriteRow(string Key, string Name, int Quantity, Texture2D? Icon);

public partial class InventorySpriteList : ScrollContainer
{
    public static void AddArrows(Control canvas, InventorySpriteList list, Vector2 position)
    {
        TextureButton Arrow(string name, Vector2 at, string prefix, int direction)
        {
            var button = new TextureButton { Name = name, Position = at, Size = new(22, 23), IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
                TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + prefix + "out").Texture,
                TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + prefix + "in").Texture,
                TextureDisabled = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + prefix + "ds").Texture };
            canvas.AddChild(button); button.Pressed += () => list.ScrollVertical += direction * 55; return button;
        }
        var up = Arrow(list.Name + "Up", position, "invup", -1);
        var down = Arrow(list.Name + "Down", position + new Vector2(0, 24), "invdn", 1);
        void Refresh() { var bar = list.GetVScrollBar(); up.Disabled = bar.Value <= bar.MinValue; down.Disabled = bar.Value + bar.Page >= bar.MaxValue; }
        list.GetVScrollBar().ValueChanged += _ => Refresh(); list.GetVScrollBar().Changed += Refresh; Refresh();
    }
    public Func<string, Variant>? DragData;
    public Func<Variant, bool>? Accepts;
    public Action<Variant>? Dropped;
    public Action<string>? Selected;
    public Action<string, Vector2>? ActionMenu;
    private VBoxContainer _rows = null!;
    public override void _Ready()
    {
        HorizontalScrollMode = ScrollMode.Disabled; VerticalScrollMode = ScrollMode.Auto;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
        _rows.AddThemeConstantOverride("separation", 0); AddChild(_rows);
    }
    public void Refresh(IEnumerable<InventorySpriteRow> items)
    {
        foreach (Node row in _rows.GetChildren()) { _rows.RemoveChild(row); row.QueueFree(); }
        foreach (var item in items)
        {
            if (item.Quantity <= 0) continue;
            var surface = new InventoryDragSurface { Name = "InventorySprite", CustomMinimumSize = new(0, 55),
                TooltipText = item.Name + (item.Quantity > 1 ? $" ×{item.Quantity}" : ""), Icon = item.Icon,
                DragData = () => DragData?.Invoke(item.Key) ?? default, Selected = () => Selected?.Invoke(item.Key),
                ActionMenu = at => ActionMenu?.Invoke(item.Key, at),
                Accepts = data => Accepts?.Invoke(data) == true, Dropped = data => Dropped?.Invoke(data) };
            surface.SetMeta("item_key", item.Key); _rows.AddChild(surface);
            // Ignore the texture's native minimum before assigning it; otherwise a long weapon keeps its
            // full native width and the scrolling column clips its shaft instead of fitting the whole image.
            var icon = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, Texture = item.Icon,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.Nearest };
            surface.AddChild(icon);
            icon.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            icon.OffsetLeft = 1; icon.OffsetTop = 1; icon.OffsetRight = -1; icon.OffsetBottom = -3;
            if (item.Quantity > 1)
            {
                var count = new Label { Text = item.Quantity.ToString(), Position = new(0, 40), Size = new(59, 13),
                    HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
                ClassicUiFonts.Apply(count, 101); count.AddThemeColorOverride("font_color", ClassicUiFonts.Green); surface.AddChild(count);
                count.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                count.OffsetTop = 40; count.OffsetRight = -2; count.OffsetBottom = -1;
            }
        }
    }
    public override bool _CanDropData(Vector2 position, Variant data) => Accepts?.Invoke(data) == true;
    public override void _DropData(Vector2 position, Variant data) { if (Accepts?.Invoke(data) == true) Dropped?.Invoke(data); }
}
