using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class ContainerLootWindow
{
    private void ConfigureClassicLootLayout(ScrollContainer oldScroll)
    {
        ClassicInterfaceSkin.Apply(this, "loot", new Rect2());
        var native = new ClassicNativeDialogCanvas(this, "loot", 96); AddChild(native); oldScroll.Hide();
        native.Place(_items, new(174, 35, 66, 277), 8); _items.ColumnTitlesVisible = false;
        _items.SetColumnExpand(0, true); _items.SetColumnClipContent(0, true);
        _items.SetColumnCustomMinimumWidth(1, 15); _items.SetColumnCustomMinimumWidth(2, 1); _items.SetColumnClipContent(2, true);
        native.Place(_art, new(42, 36, 67, 99));
        native.Place(_owner, new(26, 153, 118, 38), 9); native.Place(_description, new(26, 198, 118, 96), 8);
        _bag.AutowrapMode = TextServer.AutowrapMode.WordSmart; _bag.ClipText = true;
        native.Place(_bag, new(293, 38, 64, 267), 9);
        var overlay = ClassicNativeDialogCanvas.Overlay(this, "LootActionsOverlay");
        var actions = new HFlowContainer { Name = "ClassicLootActions" }; overlay.AddChild(actions);
        foreach (Control control in new Control[] { _one, _stack, _all, _quantity, _approach }) control.Reparent(actions, false);
        _status.Reparent(actions, false); _status.CustomMinimumSize = new(400, 28);
        void Layout() { actions.Position = new(20, Size.Y - 88); actions.Size = new(Size.X - 40, 78); native.Fit(); }
        SizeChanged += Layout; Layout(); GetOkButton().Hide();
        ClassicNativeDialogCanvas.NativeButton(native, "ClassicLootDone", new(390, 322, 120, 30), "", "Fechar", () => GetOkButton().EmitSignal(BaseButton.SignalName.Pressed));
        BuildTransferLayout(native);
    }
}

