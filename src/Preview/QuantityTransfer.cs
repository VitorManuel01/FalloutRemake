using System;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Shared integer quantity input. Both displayed status and click-time validation use the same callback.</summary>
public partial class QuantityTransfer : HBoxContainer
{
    private readonly SpinBox _quantity = new() { Name = "QuantityValue", MinValue = 1, MaxValue = 1, Step = 1, Rounded = true,
        UpdateOnTextChanged = true, CustomMinimumSize = new Vector2(100, 0) };
    private readonly Button _action = new() { Name = "QuantityTransferAction", Text = "Transferir quantidade", Disabled = true };
    private Func<int, ItemTakeStatus>? _check;
    private int _available;
    private TextureButton? _classicDone;
    public Action<int>? Requested;
    private int Quantity => double.IsFinite(_quantity.Value) && _quantity.Value >= 1 && _quantity.Value <= int.MaxValue ? (int)_quantity.Value : 0;
    public override void _Ready()
    {
        AddChild(new Label { Text = "Qtd.:" }); AddChild(_quantity); AddChild(_action);
        _quantity.ValueChanged += _ => RefreshStatus();
        _action.Pressed += () =>
        {
            _quantity.Apply(); RefreshStatus();
            if (!_action.Disabled) Requested?.Invoke(Quantity);
        };
    }
    public void Configure(int available, string action, Func<int, ItemTakeStatus>? check)
    {
        _available = Math.Max(0, available); _check = check; _action.Text = action;
        Visible = _available > 1; _quantity.Editable = _available > 0;
        _quantity.MaxValue = Math.Max(1, _available); _quantity.SetValueNoSignal(1); RefreshStatus();
    }
    private void RefreshStatus()
    {
        ItemTakeStatus status = Quantity < 1 || Quantity > _available ? ItemTakeStatus.InvalidQuantity : _check?.Invoke(Quantity) ?? ItemTakeStatus.Unsupported;
        _action.Disabled = status != ItemTakeStatus.Ready;
        if (_classicDone != null) _classicDone.Disabled = _action.Disabled;
        _action.TooltipText = _available == 0 ? "Sem quantidade disponível" : status == ItemTakeStatus.Ready
            ? $"Transferir {Quantity} {(Quantity == 1 ? "unidade" : "unidades")}" : ContainerLootWindow.Hint(status);
    }
    public void ConfigureClassicPopup(NativeInterfaceCanvas canvas, Texture2D? icon, Action cancel)
    {
        TextureButton Button(string name, Rect2 rect, string normal, string pressed, Action action)
        {
            var button = new TextureButton { Name = name, Position = rect.Position, Size = rect.Size, IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale, TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + normal).Texture,
                TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + pressed).Texture };
            canvas.AddChild(button); button.Pressed += () => { if (!button.Disabled) action(); }; return button;
        }
        int places = Math.Max(5, _available.ToString().Length);
        var counter = new InventoryQuantityDigits { Name = "InventoryQuantityCounter", Position = new(124, 45), Size = new(74, 24), Places = places };
        canvas.AddChild(counter); counter.SetValue(Quantity);
        var image = new TextureRect { Texture = icon, Position = new(18, 45), Size = new(87, 61), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore }; canvas.AddChild(image);
        Button("QuantityPlus", new(200, 46, 16, 12), "splsoff", "splson", () => _quantity.Value = Math.Min(_available, Quantity + 1));
        Button("QuantityMinus", new(200, 58, 17, 12), "snegoff", "snegon", () => _quantity.Value = Math.Max(1, Quantity - 1));
        Button("QuantityAll", new(120, 80, 94, 33), "allbon", "allboff", () => _quantity.Value = _available);
        canvas.Stencil("QuantityAllLabel", "ALL", new(120, 84, 94, 25));
        _classicDone = Button("QuantityDoneAction", new(98, 128, 15, 16), "lilredup", "lilreddn", () => _action.EmitSignal(BaseButton.SignalName.Pressed));
        Button("QuantityCancelAction", new(148, 128, 15, 16), "lilredup", "lilreddn", cancel);
        _quantity.ValueChanged += _ => { counter.SetValue(Quantity); _quantity.GetLineEdit().Text = Quantity.ToString(); }; RefreshStatus();
        string typed = "";
        canvas.GetWindow().WindowInput += input =>
        {
            if (input is not InputEventKey { Pressed: true } key) return;
            if (key.Unicode is >= 48 and <= 57)
            { typed = (typed + (char)key.Unicode); if (typed.Length > places) typed = typed[^places..]; if (int.TryParse(typed, out int value)) _quantity.Value = Math.Clamp(value, 1, _available); }
            else if (key.Keycode == Key.Enter && !_action.Disabled) _action.EmitSignal(BaseButton.SignalName.Pressed);
        };
    }
}
