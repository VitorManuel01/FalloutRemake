using System;
using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class PlayerBagWindow
{
    private string _dragContext = Guid.NewGuid().ToString();
    private InventorySpriteList _sprites = null!;
    private readonly InventoryDragSurface[] _equipmentDrops = new InventoryDragSurface[3];
    private CharacterModelPreview _bodyPreview = null!;
    private RichTextLabel _inventoryMonitor = null!;
    private Func<Hand, CarriedItem?>? _equipped;
    private Func<CarriedItem?>? _armor;
    private void BuildDragLayout()
    {
        Borderless = true; TransparentBg = true;
        WindowInput += input => { if (input is InputEventKey { Pressed: true, Keycode: Key.Escape } && GuiIsDragging()) { GuiCancelDrag(); SetInputAsHandled(); } };
        _items.Hide(); _detail.Hide(); _summary.Hide(); _native!.SetBottomReserve(0);
        _sprites = new InventorySpriteList { Name = "BagSpriteList" }; _native.AddChild(_sprites);
        _native.Place(_sprites, new(46, 35, 64, 288));
        InventorySpriteList.AddArrows(_native, _sprites, new(126, 36));
        _sprites.DragData = key => Payload("bag", key);
        _sprites.Selected = key => { if (_lines.TryGetValue(key, out var item)) Select(item); };
        _sprites.Accepts = data => CanDropInventory(data, "bag"); _sprites.Dropped = data => DropInventory(data, "bag");
        var slots = new[] { ("left", new Rect2(154, 286, 90, 61)), ("right", new Rect2(245, 286, 90, 61)), ("armor", new Rect2(154, 183, 90, 61)) };
        for (int i = 0; i < slots.Length; i++)
        {
            var (slot, rect) = slots[i];
            var drop = new InventoryDragSurface { Name = "InventoryDrop" + slot, TooltipText = slot == "armor" ? "Arraste uma armadura" : "Arraste um item para esta mão" };
            _equipmentDrops[i] = drop; _native.AddChild(drop); _native.Place(drop, rect);
            drop.DragData = () => SlotItem(slot) is { } item ? Payload(slot, RowKey(item)) : default;
            drop.Accepts = data => CanDropInventory(data, slot); drop.Dropped = data => DropInventory(data, slot);
        }
        var groundDrop = new InventoryDragSurface { Name = "InventoryDropground", TooltipText = "Arraste um item para jogar no chão" };
        _native.AddChild(groundDrop); _native.Place(groundDrop, new(297, 256, 66, 52));
        groundDrop.Accepts = data => CanDropInventory(data, "ground"); groundDrop.Dropped = data => DropInventory(data, "ground");
        var outsideDrop = new InventoryDragSurface { Name = "InventoryDropOutside", TooltipText = "Arraste para fora do inventário para jogar no chão" };
        AddChild(outsideDrop); MoveChild(outsideDrop, 0); outsideDrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        outsideDrop.Accepts = data => CanDropInventory(data, "ground"); outsideDrop.Dropped = data => DropInventory(data, "ground");
        _bodyPreview = new CharacterModelPreview { Name = "InventoryCharacterPreview", Size = new(62, 99), Position = new(173, 36) }; _native.AddChild(_bodyPreview);
        _inventoryMonitor = new RichTextLabel { Name = "InventoryMonitor", BbcodeEnabled = false, ScrollActive = false,
            MouseFilter = Control.MouseFilterEnum.Ignore, ClipContents = true };
        _native.AddChild(_inventoryMonitor); _native.Place(_inventoryMonitor, new(297, 43, 143, 191), 8);
        // Dropping an item on the character uses it on them, as the original inventory does with drugs.
        var bodyDrop = new InventoryDragSurface { Name = "InventoryDropBody", TooltipText = "Arraste um item consumível para usar no personagem" };
        _native.AddChild(bodyDrop); _native.Place(bodyDrop, new(173, 36, 62, 99));
        bodyDrop.Accepts = data => ReadDrag(data, out string source, out var item) && source is "bag" or "left" or "right" && _canUseOnSelf?.Invoke(item!) == true;
        bodyDrop.Dropped = data => { if (bodyDrop.Accepts!(data) && ReadDrag(data, out _, out var item)) UseOnSelfRequested?.Invoke(item!); };
        _sprites.ActionMenu = (key, at) => { if (_lines.TryGetValue(key, out var item)) OpenActionMenu(item, at); };
        for (int i = 0; i < 2; i++)
        {
            string slot = i == 0 ? "left" : "right";
            _equipmentDrops[i].ActionMenu = at => { if (SlotItem(slot) is { } held && _lines.TryGetValue(RowKey(held), out var item)) OpenActionMenu(item, at); };
        }
        ClassicUiFonts.Apply(_inventoryMonitor, 101); _inventoryMonitor.AddThemeColorOverride("default_color", ClassicUiFonts.Green);
    }
    private Func<CarriedItem, bool>? _canUseOnSelf;
    public Action<CarriedItem>? UseOnSelfRequested;
    public bool ActionMenuOpen => _actionMenu?.Visible == true;
    private PopupMenu? _actionMenu;
    public const int ActionLook = 0, ActionUse = 1, ActionDrop = 2, ActionCancel = 3;

    /// <summary>What "use" means here: whether the item can be taken by the player now, and taking it.</summary>
    public void ConfigureUseOnSelf(Func<CarriedItem, bool> canUse, Action<CarriedItem> use) { _canUseOnSelf = canUse; UseOnSelfRequested = use; }

    /// <summary>The original inventory's action menu for an item (CE inventory action cursor: look, use, drop, cancel).</summary>
    public void OpenActionMenu(CarriedItem item, Vector2 at)
    {
        if (_actionMenu == null)
        {
            _actionMenu = new PopupMenu { Name = "InventoryActionMenu" };
            AddChild(_actionMenu);
        }
        _actionMenu.Clear();
        _actionMenu.AddItem("Olhar", ActionLook);
        _actionMenu.AddItem("Usar", ActionUse);
        _actionMenu.SetItemDisabled(_actionMenu.GetItemIndex(ActionUse), _canUseOnSelf?.Invoke(item) != true);
        _actionMenu.AddItem("Largar", ActionDrop);
        _actionMenu.SetItemDisabled(_actionMenu.GetItemIndex(ActionDrop), _canDrop?.Invoke(item, 1) != ItemTakeStatus.Ready);
        _actionMenu.AddItem("Cancelar", ActionCancel);
        foreach (var connection in _actionMenu.GetSignalConnectionList(PopupMenu.SignalName.IdPressed))
            _actionMenu.Disconnect(PopupMenu.SignalName.IdPressed, connection["callable"].AsCallable());
        _actionMenu.IdPressed += id => ChooseAction(item, (int)id);
        _actionMenu.Position = (Vector2I)at;
        _actionMenu.Popup();
    }

    /// <summary>Runs an action-menu choice (also what the checks call).</summary>
    public void ChooseAction(CarriedItem item, int action)
    {
        _actionMenu?.Hide();
        switch (action)
        {
            case ActionLook: Select(item); break;
            case ActionUse: if (_canUseOnSelf?.Invoke(item) == true) UseOnSelfRequested?.Invoke(item); break;
            case ActionDrop: RequestDrop(item, Math.Max(1, BagAvailableQuantity(item))); break;
        }
    }

    public void SetPresentation(PlayerCharacter character, string monitor, Func<Hand, CarriedItem?> equipped, Func<CarriedItem?> armor, PlayerOutfitKind outfit = PlayerOutfitKind.Tribal)
    {
        _equipped = equipped; _armor = armor;
        _bodyPreview.SetAppearance(CharacterAppearanceCatalog.For(character), outfit); _inventoryMonitor.Text = monitor;
        RefreshDragInventory();
    }
    public void SetPlayerOutfit(PlayerOutfitKind outfit) => _bodyPreview?.SetOutfit(outfit);
    private CarriedItem? SlotItem(string slot) => slot == "armor" ? _armor?.Invoke() : _equipped?.Invoke(slot == "left" ? Hand.Left : Hand.Right);
    private Variant Payload(string source, string key) => Visible && _lines.ContainsKey(key) ? InventoryDragData.Create(_dragContext, source, key) : default;
    private bool ReadDrag(Variant data, out string source, out CarriedItem? item)
    {
        item = null;
        return InventoryDragData.Read(data, _dragContext, out source, out string key) && IsInsideTree() && Visible && _lines.TryGetValue(key, out item);
    }
    private int BagAvailableQuantity(CarriedItem item)
    {
        int equipped = (_equipped?.Invoke(Hand.Left) is { } l && RowKey(l) == RowKey(item) ? 1 : 0)
            + (_equipped?.Invoke(Hand.Right) is { } r && RowKey(r) == RowKey(item) ? 1 : 0)
            + (_worn?.Invoke(item) == true ? 1 : 0);
        return Math.Max(0, item.Quantity - equipped);
    }
    private void RequestDrop(CarriedItem item, int available)
    {
        string key = RowKey(item);
        Texture2D? icon = _items.GetRoot()?.GetChildren().FirstOrDefault(r => r.GetMetadata(0).AsString() == key)?.GetIcon(0);
        if (available > 1)
            InventoryQuantityPopup.Open(this, available, () => Visible && _lines.ContainsKey(key),
                q => _canDrop?.Invoke(item, q) ?? ItemTakeStatus.Unsupported, q => DropRequested?.Invoke(item, q), icon);
        else if (_canDrop?.Invoke(item, 1) == ItemTakeStatus.Ready) DropRequested?.Invoke(item, 1);
    }
    private bool CanDropInventory(Variant data, string target)
    {
        if (!ReadDrag(data, out string source, out var item) || source == target) return false;
        if (target == "ground") return _canDrop?.Invoke(item!, 1) == ItemTakeStatus.Ready;
        if (target == "bag") return source == "armor" ? _canWear?.Invoke(item!) == HandStatus.Ready
            : source is "left" or "right" && _canWield?.Invoke(item!, source == "left" ? Hand.Left : Hand.Right) == HandStatus.Ready;
        return target == "armor" ? _canWear?.Invoke(item!) == HandStatus.Ready
            : _canWield?.Invoke(item!, target == "left" ? Hand.Left : Hand.Right) == HandStatus.Ready;
    }
    private void DropInventory(Variant data, string target)
    {
        if (!CanDropInventory(data, target) || !ReadDrag(data, out string source, out var item)) return;
        if (target == "ground")
        {
            if (source is "left" or "right" && item!.Quantity > 1) PutAwayRequested?.Invoke(source == "left" ? Hand.Left : Hand.Right);
            else if (source == "armor" && item!.Quantity > 1) TakeOffRequested?.Invoke();
            RequestDrop(item!, source == "bag" ? Math.Max(1, BagAvailableQuantity(item!)) : 1);
            return;
        }
        if (target == "bag") { if (source == "armor") TakeOffRequested?.Invoke(); else PutAwayRequested?.Invoke(source == "left" ? Hand.Left : Hand.Right); }
        else if (target == "armor") WearRequested?.Invoke(item!);
        else WieldRequested?.Invoke(item!, target == "left" ? Hand.Left : Hand.Right);
    }
    private void RefreshDragInventory()
    {
        if (_sprites == null) return;
        _dragContext = Guid.NewGuid().ToString();
        Texture2D? Icon(CarriedItem item) => _items.GetRoot()?.GetChildren().FirstOrDefault(r => r.GetMetadata(0).AsString() == RowKey(item))?.GetIcon(0);
        var rows = _lines.Values.Select(item =>
        {
            int equipped = (_equipped?.Invoke(Hand.Left) is { } l && RowKey(l) == RowKey(item) ? 1 : 0)
                + (_equipped?.Invoke(Hand.Right) is { } r && RowKey(r) == RowKey(item) ? 1 : 0)
                + (_worn?.Invoke(item) == true ? 1 : 0);
            return new InventorySpriteRow(RowKey(item), _text?.Invoke(item)?.Name ?? "Item", Math.Max(0, item.Quantity - equipped), Icon(item));
        }).Where(r => r.Quantity > 0);
        _sprites.Refresh(rows);
        for (int i = 0; i < _equipmentDrops.Length; i++)
        {
            string slot = i == 0 ? "left" : i == 1 ? "right" : "armor";
            var texture = SlotItem(slot) is { } item ? Icon(item) : null;
            _equipmentDrops[i].Icon = texture;
            (i == 0 ? _leftHandArt : i == 1 ? _rightHandArt : _armorArt).Texture = texture;
        }
    }
}
