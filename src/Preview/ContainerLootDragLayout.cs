using System;
using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class ContainerLootWindow
{
    private ClassicNativeDialogCanvas _transferCanvas = null!;
    private InventorySpriteList _playerSprites = null!, _containerSprites = null!;
    private CharacterModelPreview _looterPreview = null!;
    private ContainerModelPreview _containerModelPreview = null!;
    private TextureRect _containerPortrait = null!;
    private RichTextLabel _transferStatus = null!;
    private Button _approachHotspot = null!;
    private string _transferContext = Guid.NewGuid().ToString();
    private CarriedItem[] _carriedRows = Array.Empty<CarriedItem>();
    private Func<CarriedItem, int, ItemTakeStatus>? _canDeposit;
    public Action<CarriedItem, int>? DepositRequested;
    private void BuildTransferLayout(ClassicNativeDialogCanvas canvas)
    {
        Borderless = true; TransparentBg = true;
        WindowInput += input => { if (input is InputEventKey { Pressed: true, Keycode: Key.Escape } && GuiIsDragging()) { GuiCancelDrag(); SetInputAsHandled(); } };
        _transferCanvas = canvas; canvas.SetBottomReserve(0);
        _items.Hide(); _art.Hide(); _description.Hide(); _bag.Hide(); _owner.Hide();
        _looterPreview = new CharacterModelPreview { Name = "LootCharacterPreview", Position = new(43, 37), Size = new(63, 99) }; canvas.AddChild(_looterPreview);
        _transferStatus = new RichTextLabel { Name = "TransferStatus", BbcodeEnabled = false, ScrollActive = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        canvas.AddChild(_transferStatus); canvas.Place(_transferStatus, new(26, 158, 118, 105), 8); ClassicUiFonts.Apply(_transferStatus, 101);
        _transferStatus.AddThemeColorOverride("default_color", ClassicUiFonts.Green);
        _approachHotspot = ClassicNativeDialogCanvas.NativeButton(canvas, "LootApproachKnob", new(28, 279, 110, 50), "", "Aproximar-se do recipiente", () => { if (!_approach.Disabled) _approach.EmitSignal(BaseButton.SignalName.Pressed); });
        _containerPortrait = new TextureRect { Name = "LootContainerPortrait", Position = new(425, 37), Size = new(64, 98),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest }; canvas.AddChild(_containerPortrait);
        _containerModelPreview = new ContainerModelPreview { Name = "LootContainerModelPreview", Position = new(425, 37), Size = new(64, 98), Visible = false };
        canvas.AddChild(_containerModelPreview);
        _playerSprites = new InventorySpriteList { Name = "TransferPlayerItems" }; canvas.AddChild(_playerSprites); canvas.Place(_playerSprites, new(174, 37, 64, 300));
        _containerSprites = new InventorySpriteList { Name = "TransferContainerItems" }; canvas.AddChild(_containerSprites); canvas.Place(_containerSprites, new(293, 37, 64, 300));
        InventorySpriteList.AddArrows(canvas, _playerSprites, new(128, 36));
        InventorySpriteList.AddArrows(canvas, _containerSprites, new(379, 36));
        _playerSprites.DragData = key => InventoryDragData.Create(_transferContext, "player", key);
        _containerSprites.DragData = key => InventoryDragData.Create(_transferContext, "container", key);
        _playerSprites.Accepts = data => CanTransfer(data, "player"); _playerSprites.Dropped = data => TransferDrop(data, "player");
        _containerSprites.Accepts = data => CanTransfer(data, "container"); _containerSprites.Dropped = data => TransferDrop(data, "container");
        _containerSprites.Selected = key =>
        {
            var row = _items.GetRoot()?.GetChildren().FirstOrDefault(r => r.GetMetadata(0).AsString() == key);
            if (row != null) { row.Select(0); ShowSelected(); }
        };
        ((Control)_one.GetParent()).Hide();
        _all.Reparent(canvas, false); canvas.Place(_all, new(432, 204, 39, 41)); _all.Text = "";
        foreach (string state in new[] { "normal", "hover", "disabled", "pressed" })
            _all.AddThemeStyleboxOverride(state, new StyleBoxTexture { Texture = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + (state == "pressed" ? "invmadn" : "invmaup")).Texture });
        _all.SetMeta("asset_id", "vanilla:art/intrface/invmaup");
        // Clear the legacy text/style minimum before assigning the source button's exact native bounds.
        _all.Size = new(39, 41);
    }
    public void SetTransferPresentation(PlayerCharacter character, CarriedItem[] carried, Func<CarriedItem, Texture2D?> artwork,
        Func<CarriedItem, string> name, Func<CarriedItem, int, ItemTakeStatus> canDeposit, Texture2D? ownerArt,
        PlayerOutfitKind outfit = PlayerOutfitKind.Tribal, PackedScene? ownerModelScene = null, string? ownerModelPath = null,
        float ownerModelYaw = 0f, string? ownerModelPoseClip = null)
    {
        _transferContext = Guid.NewGuid().ToString(); _carriedRows = carried; _canDeposit = canDeposit;
        _approachHotspot.Disabled = _approach.Disabled;
        var unavailable = _lines.Values.Where(i => i.Quantity > 0).Select(i => _canTake!(i.Key, 1)).FirstOrDefault(s => s != ItemTakeStatus.Ready);
        _transferStatus.Text = unavailable == ItemTakeStatus.Ready ? "" : StatusHint(unavailable);
        _looterPreview.SetAppearance(CharacterAppearanceCatalog.For(character), outfit); _containerPortrait.Texture = ownerArt;
        if (ownerArt != null)
        {
            Vector2 logical = ownerArt.HasMeta("logical_size") ? ownerArt.GetMeta("logical_size").AsVector2() : ownerArt.GetSize();
            float scale = Math.Min(1, Math.Min(60 / logical.X, 100 / logical.Y));
            _containerPortrait.Size = logical * scale; _containerPortrait.Position = new Vector2(426, 39) + (new Vector2(60, 100) - _containerPortrait.Size) / 2;
        }
        bool has3d = _containerModelPreview.SetModel(ownerModelScene, ownerModelPath, ownerModelYaw, ownerModelPoseClip);
        _containerModelPreview.Visible = has3d;
        _containerPortrait.Visible = !has3d && ownerArt != null;
        _playerSprites.Refresh(carried.Select(i => new InventorySpriteRow(PlayerBagWindow.RowKey(i), name(i), i.Quantity, artwork(i))));
        _containerSprites.Refresh(_lines.Values.Select(i => new InventorySpriteRow(i.Key, _text?.Invoke(i.Source)?.Name ?? "Item", i.Quantity,
            _items.GetRoot()?.GetChildren().FirstOrDefault(r => r.GetMetadata(0).AsString() == i.Key)?.GetIcon(0))));
    }
    public void SetPlayerOutfit(PlayerOutfitKind outfit) => _looterPreview?.SetOutfit(outfit);
    private bool CanTransfer(Variant data, string target)
    {
        if (!IsInsideTree() || !Visible || !InventoryDragData.Read(data, _transferContext, out string source, out string key) || source == target) return false;
        if (target == "player") return source == "container" && _lines.ContainsKey(key) && _canTake?.Invoke(key, 1) == ItemTakeStatus.Ready;
        return source == "player" && _carriedRows.FirstOrDefault(i => PlayerBagWindow.RowKey(i) == key) is { } item && _canDeposit?.Invoke(item, 1) == ItemTakeStatus.Ready;
    }
    private void TransferDrop(Variant data, string target)
    {
        if (!CanTransfer(data, target) || !InventoryDragData.Read(data, _transferContext, out _, out string key)) return;
        string context = _transferContext; bool Current() => IsInsideTree() && Visible && _transferContext == context;
        Texture2D? icon = FindChildren("*", recursive: true, owned: false).OfType<InventoryDragSurface>()
            .FirstOrDefault(r => r.HasMeta("item_key") && r.GetMeta("item_key").AsString() == key)?.Icon;
        if (target == "player")
        {
            int quantity = _lines[key].Quantity;
            InventoryQuantityPopup.Open(this, quantity, Current, q => _canTake!(key, q), q => TakeRequested?.Invoke(key, q), icon);
        }
        else
        {
            var item = _carriedRows.Single(i => PlayerBagWindow.RowKey(i) == key);
            InventoryQuantityPopup.Open(this, item.Quantity, Current, q => _canDeposit!(item, q), q => DepositRequested?.Invoke(item, q), icon);
        }
    }
}
