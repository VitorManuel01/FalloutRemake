using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _inventoryDragTest;
    private async Task CheckInventoryDrag()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? file = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters;
        void Assert(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
        async Task Frames(int count = 3) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Shot(string name) { if (_capture != null) await Capture(Path.ChangeExtension(_capture, name + ".png")); }
        void Move(Window window, Vector2 at, Vector2 relative, bool down)
        {
            at = GetTree().Root.GetScreenTransform().AffineInverse() * (window.GetScreenTransform() * at);
            using var motion = new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = relative, ButtonMask = down ? MouseButtonMask.Left : 0 };
            GetTree().Root.PushInput(motion, true);
        }
        void Button(Window window, Vector2 at, bool down)
        {
            at = GetTree().Root.GetScreenTransform().AffineInverse() * (window.GetScreenTransform() * at);
            using var click = new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left,
                Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 };
            GetTree().Root.PushInput(click, true);
        }
        async Task<Variant> Begin(Control source)
        {
            var window = source.GetWindow(); Vector2 at = source.GetGlobalRect().GetCenter();
            Move(window, at, Vector2.Zero, false); await Frames(); Button(window, at, true); await Frames();
            Move(window, at + new Vector2(24, 0), new(24, 0), true); await Frames();
            Assert(window.GuiIsDragging(), "Mouse press/motion failed to start native inventory drag: " + source.GetPath());
            return window.GuiGetDragData();
        }
        async Task Drag(Control source, Control target, Action? beforeRelease = null)
        {
            var window = source.GetWindow(); await Begin(source); beforeRelease?.Invoke();
            Vector2 at = target.GetGlobalRect().GetCenter(); Move(window, at, new(40, 0), true); await Frames();
            GD.Print($"INVENTORY_DRAG_HOVER: {target.Name} at {at}; hovered={window.GuiGetHoveredControl()?.GetPath()}; data={window.GuiGetDragData()}; accepts={(target is InventoryDragSurface surface ? surface._CanDropData(Vector2.Zero, window.GuiGetDragData()) : target is InventorySpriteList list && list._CanDropData(Vector2.Zero, window.GuiGetDragData()))}");
            Button(window, at, false); await Frames(5);
            Assert(!window.GuiIsDragging(), "Native drag remained active after mouse release.");
        }
        InventoryDragSurface Row(Node window, string key) => window.FindChildren("*", recursive: true, owned: false)
            .OfType<InventoryDragSurface>().Single(r => r.HasMeta("item_key") && r.GetMeta("item_key").AsString() == key);
        try
        {
            _checkingNavigation = true; _combatEncounters = false; StartWithCharacter(PlayerCharacter.Neutral);
            OpenBag(); await Frames(); var starter = _campaign.Carried.Single(_campaign.IsStartingItem); string starterKey = PlayerBagWindow.RowKey(starter);
            var sourceRow = Row(_bag!, starterKey);
            var sourceIcon = sourceRow.GetChildren().OfType<TextureRect>().Single();
            Assert(sourceRow.GetGlobalRect().Grow(.2f).Encloses(sourceIcon.GetGlobalRect()),
                $"Inventory icon is clipped: texture={sourceIcon.Texture?.GetSize()}, icon={sourceIcon.Size}, row={sourceRow.Size}.");
            await Shot("inventory-drag-bag");
            await Drag(Row(_bag!, starterKey), (Control)_bag!.FindChild("InventoryDropleft", true, false),
                () => Assert(_campaign.Held(Hand.Left) == null, "Drag mutated equipment before release."));
            Assert(_campaign.Held(Hand.Left)?.ItemKey == starter.Source.Key, "Dropping in ITEM1 did not equip the initial spear.");
            Assert(((TextureRect)_hud.Modular.FindChild("HudEquippedItem", true, false)).Texture == InventoryTexture(starter.Map, starter.Source), "HUD does not show the actual equipped inventory sprite.");
            await Shot("inventory-drag-equipped");
            await Drag((Control)_bag!.FindChild("InventoryDropleft", true, false), (Control)_bag.FindChild("InventoryDropright", true, false));
            Assert(_campaign.Held(Hand.Left) == null && _campaign.Held(Hand.Right)?.ItemKey == starter.Source.Key, "Moving a unique item between hands duplicated it.");
            await Drag((Control)_bag.FindChild("InventoryDropright", true, false), (Control)_bag.FindChild("BagSpriteList", true, false));
            Assert(_campaign.Held(Hand.Right) == null && _campaign.Carried.Count(_campaign.IsStartingItem) == 1, "Returning to the bag lost/duplicated the item.");
            await Drag(Row(_bag, starterKey), (Control)_bag.FindChild("InventoryDropground", true, false));
            Assert(_campaign.GroundItems.Length == 1 && !_campaign.Carried.Any(_campaign.IsStartingItem), "Dropping on InventoryDropground did not place the item on the ground.");
            CloseBag(); RefreshInteractionHighlights(true);
            Assert(_interactionGold?.HighlightedIds.Any(id => id.StartsWith("ground:", StringComparison.Ordinal)) == true, "Dropped ground item was not highlighted in gold with ALT.");
            ClearInteractionHighlights();
            Assert(PickUpGroundItem() && _campaign.GroundItems.Length == 0 && _campaign.Carried.Count(_campaign.IsStartingItem) == 1, "Picking up from the ground did not restore the dropped item to the bag.");
            OpenBag(); await Frames();
            var before = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
            await Drag(Row(_bag, starterKey), (Control)_bag.FindChild("InventoryDroparmor", true, false));
            Assert(before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))), "A weapon was accepted as armor.");
            GD.Print("INVENTORY_DRAG_EQUIPMENT_OK: actual mouse press/motion/release equips, moves unique item between hands, returns to bag, rejects armor, no mutation before release; live HUD sprite.");
            Variant stale = await Begin(Row(_bag, starterKey));
            using (var esc = new InputEventKey { Pressed = true, Keycode = Key.Escape, PhysicalKeycode = Key.Escape }) GetTree().Root.PushInput(esc, true);
            await Frames(); Button(GetTree().Root, Vector2.Zero, false);
            await Frames(); CloseBag(); await Frames(); OpenBag(); await Frames();
            var drop = (InventoryDragSurface)_bag!.FindChild("InventoryDropleft", true, false);
            Assert(!drop._CanDropData(Vector2.Zero, stale), "Reopened inventory accepted stale drag data."); drop._DropData(Vector2.Zero, stale);
            Assert(_campaign.Held(Hand.Left) == null, "Canceled/old drag equipped an item."); CloseBag();
            GD.Print("INVENTORY_DRAG_GUARDS_OK: canceled drag and closed/reopened-window payloads leave equipment and counts unchanged.");

            if (!_walkMode) ToggleWalkMode(); RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            var pot = _layout.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            RequestWalk(ContainerApproach(pot.Source)!.Value); CompleteReadabilityWalk(); SelectObject(pot); OpenLoot(); await Frames();
            Assert(((Control)_loot!.FindChild("TakeAllAction", true, false)).Size.IsEqualApprox(new Vector2(39, 41)), "TAKE ALL does not use its original native button dimensions.");
            var portrait = (TextureRect)_loot.FindChild("LootContainerPortrait", true, false);
            Assert(portrait.Texture?.GetMeta("object_fid").AsInt32() == pot.Source.Header.Fid && portrait.Texture.GetWidth() == 23 && portrait.Texture.GetHeight() == 24,
                "Loot portrait did not use the real pot's world FRM.");
            var chest = _map!.AllObjects.FirstOrDefault(o => o.Header.Fid == 0x83);
            if (chest != null) Assert(ObjectPortraitTexture(chest.Header.Fid, chest.Header.Rotation) is { } chestArt && chestArt.GetMeta("frame_index").AsInt32() == 3,
                "Chest portrait did not use its last/open frame.");
            var powder = _campaign.ContainerContents(pot.Source.Key).Single(i => i.Quantity > 0);
            await Shot("inventory-drag-transfer");
            await Drag(Row(_loot!, powder.Key), (Control)_loot!.FindChild("TransferPlayerItems", true, false));
            Assert(_campaign.Carried.Any(i => i.Source.Key == powder.Source.Key), "Right-to-left drop did not take the original item.");
            var carriedPowder = _campaign.Carried.Single(i => i.Source.Key == powder.Source.Key);
            await Drag(Row(_loot!, PlayerBagWindow.RowKey(carriedPowder)), (Control)_loot!.FindChild("TransferContainerItems", true, false));
            Assert(!_campaign.Carried.Any(i => i.Source.Key == powder.Source.Key), "Left-to-right drop did not return to the container.");
            await Drag(Row(_loot, starterKey), (Control)_loot.FindChild("TransferContainerItems", true, false));
            Assert(!_campaign.Carried.Any(_campaign.IsStartingItem), "The starting spear was not deposited in the ordinary container.");
            CloseLoot(); SaveCheckpoint(); ResetWalker(); LoadCheckpoint(); SelectObject(_layout!.Objects.Single(o => o.Source.Key == pot.Source.Key)); OpenLoot(); await Frames();
            Assert(!_campaign.Carried.Any(_campaign.IsStartingItem), "Save/load duplicated the deposited initial spear.");
            var stored = _campaign.ContainerContents(pot.Source.Key).Single(i => i.Source.Key == starter.Source.Key);
            await Drag(Row(_loot!, stored.Key), (Control)_loot!.FindChild("TransferPlayerItems", true, false));
            Assert(_campaign.Carried.Count(_campaign.IsStartingItem) == 1, "Stored item did not return with its original identity.");
            await Shot("inventory-drag-restored"); CloseLoot();
            GD.Print("INVENTORY_DRAG_TRANSFER_OK: mouse drag both directions on original pot, foreign starting spear deposit, v14 save/reset/load without duplicate, exact source reclaimed.");

            // A three-unit UI fixture verifies the quantity modal without changing any original MAP stack.
            var fixture = new ContainerLootWindow { Name = "QuantityDragFixture", Size = new(900, 630), Theme = _hud.GetChild<Control>(0).Theme };
            _hud.AddChild(fixture); int committed = 0;
            fixture.Refresh("Quantity fixture", new[] { new ContainerItem(powder.Source, 3) }, _ => null, (_, q) => q is >= 1 and <= 3 ? ItemTakeStatus.Ready : ItemTakeStatus.InvalidQuantity,
                0, false, 0, 150, _ => 1, artwork: _ => InventoryTexture(3, powder.Source));
            fixture.SetTransferPresentation(_campaign.Character, Array.Empty<CarriedItem>(), _ => null, _ => "", (_, _) => ItemTakeStatus.Unsupported, null);
            fixture.TakeRequested = (_, q) => committed += q; fixture.PopupCenteredClamped(new(900, 630), .92f); await Frames();
            await Drag(Row(fixture, powder.Source.Key), (Control)fixture.FindChild("TransferPlayerItems", true, false));
            var quantityDialog = (AcceptDialog)fixture.FindChild("InventoryQuantityDialog", true, false);
            Assert(quantityDialog.Visible && committed == 0, "Stack changed before quantity confirmation.");
            await Shot("inventory-drag-quantity");
            var quantity = (QuantityTransfer)quantityDialog.FindChild("DragQuantity", true, false); var oldConfirm = quantity.Requested!;
            ((SpinBox)quantityDialog.FindChild("QuantityValue", true, false)).Value = 2;
            await Frames();
            var confirm = (Control)quantityDialog.FindChild("QuantityDoneAction", true, false);
            Vector2 center = confirm.GetGlobalRect().GetCenter(); Move(quantityDialog, center, Vector2.Zero, false); await Frames();
            GD.Print($"INVENTORY_QUANTITY_INPUT: value={((SpinBox)quantityDialog.FindChild("QuantityValue", true, false)).Value}; text={((SpinBox)quantityDialog.FindChild("QuantityValue", true, false)).GetLineEdit().Text}; disabled={((BaseButton)confirm).Disabled}");
            Button(quantityDialog, center, true); Button(quantityDialog, center, false); await Frames();
            Assert(committed == 2, $"Quantity confirmation transferred {committed} instead of two units."); oldConfirm(2); Assert(committed == 2, "Double confirmation duplicated the transfer.");
            fixture.Hide(); fixture.QueueFree();
            GD.Print("INVENTORY_DRAG_QUANTITY_OK: controlled three-unit UI fixture opens quantity modal on real drag, commits two only after confirm and rejects duplicate callback; original MAP quantities unchanged.");
            GD.Print("INVENTORY_DRAG_TEST_OK");
        }
        finally
        {
            CloseBag(); CloseLoot(); _checkingNavigation = checking; _combatEncounters = encounters;
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (file != null) File.WriteAllBytes(CheckpointPath, file); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
