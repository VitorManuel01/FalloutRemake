using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _companionInventoryTest;

    private async Task CheckCompanionInventory()
    {
        const string ally = "fixture:ally", other = "fixture:other", foe = "fixture:ant", pot = "fixture:pot";
        const string gun = "fixture:pistol", ammo = "fixture:ammo", catalogHash = "companion-inventory-fixture";
        var original = _campaign!;
        MapDocument map = FixtureMap();
        var world = new WorldSession(_ => map, new[] { 3 });
        try
        {
            OpenBag();
            Require(!Node<Button>(_bag!, "BagCompanionsAction").Visible, "Campaign without an eligible ally exposed the action.");
            CloseBag();
            _campaign = world;
            world.JoinCompanionEquipmentTest(ally);
            world.JoinCompanionEquipmentTest(other);
            Require(world.TakeItem(pot, gun, 1, false) == ItemTakeStatus.Ready && world.TakeItem(pot, ammo, 3, false) == ItemTakeStatus.Ready,
                "Could not collect the fixture equipment.");
            Require(world.Wield(world.Carried.Single(i => i.Source.Key == gun), Hand.Left, false) == HandStatus.Ready, "Could not equip the player's pistol.");

            var dialog = await Open();
            var picker = Node<OptionButton>(dialog, "CompanionSelector");
            var player = Node<ItemList>(dialog, "CompanionPlayerItems");
            var stock = Node<ItemList>(dialog, "CompanionCarriedItems");
            Require(picker.ItemCount == 2 && stock.ItemCount == 0 && player.ItemCount == 2
                && player.Size.X > 180 && player.Size.Y > 100 && stock.Size.X > 180 && stock.Size.Y > 100,
                $"Inventory layout {dialog.Size}, selector {picker.ItemCount}, player {player.ItemCount} at {player.Size}, ally {stock.ItemCount} at {stock.Size}.");
            Select(player, Index(world.Carried, gun));
            Press(dialog, "GiveCompanionItem");
            Require(world.Held(Hand.Left) == null && world.CompanionItems(ally).Single().Source.Key == gun
                && _bag!.TotalQuantity == 3, "Giving the pistol did not update custody, the hand and the parent bag.");
            Select(stock, 0);
            Press(dialog, "EquipCompanionWeapon");
            string equippedText = Node<Label>(dialog, "CompanionMainWeapon").Text;
            Require(world.CompanionWeapon(ally) == new HeldItem(3, gun) && !equippedText.EndsWith("Vazia"),
                "Equipping did not update the saved hand and its display.");

            Select(player, 0);
            Press(dialog, "GiveCompanionItem");
            var quantity = Node<AcceptDialog>(dialog, "InventoryQuantityDialog");
            Require(quantity.Visible && world.Carried.Single().Quantity == 3, "Opening the popup changed stock.");
            quantity.EmitSignal(AcceptDialog.SignalName.Canceled);
            await Frames();
            Require(world.Carried.Single().Quantity == 3, "Canceling the popup changed stock.");
            Press(dialog, "GiveCompanionItem");
            await ApplyQuantity(dialog, 2);
            Require(world.CompanionItems(ally).Single(i => i.Source.Key == ammo).Quantity == 2 && world.Carried.Single().Quantity == 1
                && world.CarriedRounds(world.Carried.Single()) == 24, "Giving a partial stack changed the wrong boxes or rounds.");

            Pick(picker, 1);
            Require(stock.ItemCount == 0 && Node<Button>(dialog, "TakeCompanionItem").Disabled
                && Node<Label>(dialog, "CompanionMainWeapon").Text.EndsWith("Vazia"), "The other ally inherited stock, selection or weapon.");
            Pick(picker, 0);
            Select(stock, Index(world.CompanionItems(ally), ammo));
            Press(dialog, "TakeCompanionItem");
            await ApplyQuantity(dialog, 1);
            Require(world.Carried.Single().Quantity == 2 && world.CarriedRounds(world.Carried.Single()) == 34,
                "Retrieving one box did not return its 10 rounds to the player.");

            Press(dialog, "GiveCompanionItem");
            quantity = Node<AcceptDialog>(dialog, "InventoryQuantityDialog");
            await Frames();
            world.BeginCombat(new(world.Location, new[] { foe }, "player"), world.PlayerWeapon(), new SeededCombatRandom(7));
            RefreshBag();
            Require(!Node<Button>(_bag!, "BagCompanionsAction").Visible, "The action stayed available during combat.");
            Press(quantity, "QuantityDoneAction");
            Require(world.Carried.Single().Quantity == 2, "A pending transfer reached combat.");
            world.AbandonCombat();
            CloseBag();
            await Frames();
            Require(!GodotObject.IsInstanceValid(dialog) && !GodotObject.IsInstanceValid(quantity), "Closing the bag left an active child window.");

            byte[] saved = CheckpointFile.Encode(world.Capture(catalogHash));
            _campaign = world = WorldSession.Restore(_ => map, new[] { 3 }, CheckpointFile.Decode(saved), catalogHash,
                companionEligible: (sourceMap, source) => sourceMap == map && source.Key is ally or other);
            dialog = await Open();
            stock = Node<ItemList>(dialog, "CompanionCarriedItems");
            Require(Node<Label>(dialog, "CompanionMainWeapon").Text == equippedText && stock.ItemCount == 2
                && saved.SequenceEqual(CheckpointFile.Encode(world.Capture(catalogHash))), "The reloaded interface or checkpoint lost equipment.");
            Select(stock, Index(world.CompanionItems(ally), gun));
            Press(dialog, "TakeCompanionItem");
            Require(world.CompanionWeapon(ally) == null && world.Carried.Any(i => i.Source.Key == gun)
                && Node<Label>(dialog, "CompanionMainWeapon").Text.EndsWith("Vazia"), "Retrieving the pistol did not clear the ally's hand.");
            dialog.EmitSignal(AcceptDialog.SignalName.Canceled);
            Require(_bag?.Visible == true, "Closing companion inventory also closed the player's bag.");
            GD.Print("CMP001_COMPANION_INVENTORY_OK: roster, both transfers, partial ammunition, equipped hand, combat guard, and checkpoint reopen.");
        }
        finally
        {
            CloseBag();
            _campaign = original;
        }

        async Task<CompanionInventoryWindow> Open()
        {
            OpenBag();
            await Frames();
            var button = Node<Button>(_bag!, "BagCompanionsAction");
            Require(button.Visible && button.IsVisibleInTree() && button.Size.X >= 100, "The companion entry is missing from the bag.");
            var root = GetTree().Root;
            Vector2 point = root.GetScreenTransform().AffineInverse() * (_bag!.GetScreenTransform() * button.GetGlobalRect().GetCenter());
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            root.PushInput(motion, true);
            foreach (bool down in new[] { true, false })
            {
                using var click = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                    Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 };
                root.PushInput(click, true);
            }
            await Frames();
            var dialog = Node<CompanionInventoryWindow>(_bag!, "CompanionInventoryWindow");
            Require(dialog.Visible && dialog.Exclusive, "The management window was not opened as a modal.");
            return dialog;
        }
        async Task Frames()
        {
            for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        async Task ApplyQuantity(CompanionInventoryWindow dialog, int count)
        {
            var popup = Node<AcceptDialog>(dialog, "InventoryQuantityDialog");
            Node<SpinBox>(popup, "QuantityValue").Value = count;
            Press(popup, "QuantityDoneAction");
            await Frames();
            Require(!GodotObject.IsInstanceValid(popup), "The quantity confirmation did not close.");
        }
        MapDocument FixtureMap()
        {
            // The rows and map are synthetic. Read the weapon, ammunition and critter stats from the installed PROs.
            var prototypes = new PrototypeCatalog(new ResourceCatalog(new GameData(_directory!).Read));
            Prototype pistol = prototypes.Get(8), rounds = prototypes.Get(29);
            Prototype human = prototypes.Get(CameronPid), ant = prototypes.Get(GiantAntPid);
            Prototype vessel = _map!.Prototypes.First(proto => proto is { Type: 0, Subtype: 1 });
            MapObject Obj(string key, int id, Prototype proto, int hex, Dictionary<string, int> state) => new(key, id, 0, 0, 0,
                new ObjectHeader(id, hex, 0, 0, 0, 0, 0, 0, proto.Fid, 0, 0, proto.Pid, -1, 0, 0, 0, -1, -1),
                0, 0, 0, proto.Subtype, state, Array.Empty<InventoryEntry>());
            var container = Obj(pot, 1, vessel, 20101, new() { ["flags"] = 0 }) with
            {
                InventoryCount = 2, InventoryCapacity = 2,
                Inventory = new[]
                {
                    new InventoryEntry(10, 1, Obj(gun, 2, pistol, -1, new() { ["ammoQuantity"] = 0, ["ammoTypePid"] = rounds.Pid })),
                    new InventoryEntry(20, 3, Obj(ammo, 3, rounds, -1, new() { ["ammoQuantity"] = 10 }))
                }
            };
            MapObject[] objects =
            {
                container, Obj(ally, 4, human, 20301, new() { ["hp"] = 20, ["team"] = 0 }),
                Obj(other, 5, human, 20302, new() { ["hp"] = 20, ["team"] = 0 }),
                Obj(foe, 6, ant, 20300, new() { ["hp"] = 6, ["team"] = 1 })
            };
            var header = new MapHeader(20, Encoding.ASCII.GetBytes("CMPUI.MAP"), 20100, 0, 0, 0, 0, 0, 0, 0, 3, 0, new int[44]);
            var prefix = new MapPrefix(header, Array.Empty<int>(), Array.Empty<int>(), new[] { new MapLayer(0, Array.Empty<SquareTile>()) },
                0, ReadOnlyMemory<byte>.Empty);
            return new MapDocument(new("maps/cmpui.map", "synthetic", 0, "cmp-ui"), prefix, Array.Empty<ScriptGroup>(), 0, objects.Length,
                new[] { new ObjectLayer(0, 0, objects.Length, objects) }, new[] { pistol, rounds, human, ant, vessel },
                Array.Empty<ScriptBinding>(), null, Array.Empty<ResourceIdentity>(), Array.Empty<ImportDiagnostic>(), 0);
        }
        static void Require(bool passed, string message) { if (!passed) throw new InvalidDataException(message); }
        static T Node<T>(Node parent, string name) where T : Node =>
            parent.FindChild(name, true, false) as T ?? throw new InvalidDataException($"Missing {name}.");
        static int Index(CarriedItem[] rows, string key) => Array.FindIndex(rows, i => i.Source.Key == key);
        static void Press(Node parent, string name) => Node<BaseButton>(parent, name).EmitSignal(BaseButton.SignalName.Pressed);
        static void Select(ItemList list, int index) { list.Select(index); list.EmitSignal(ItemList.SignalName.ItemSelected, index); }
        static void Pick(OptionButton picker, int index) { picker.Select(index); picker.EmitSignal(OptionButton.SignalName.ItemSelected, index); }
    }
}
