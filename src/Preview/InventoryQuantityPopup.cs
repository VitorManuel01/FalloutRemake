using System;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public static class InventoryQuantityPopup
{
    public static void Open(Window owner, int available, Func<bool> current, Func<int, ItemTakeStatus> check, Action<int> commit, Texture2D? icon = null)
    {
        if (available <= 0 || !current()) return;
        if (available == 1) { if (check(1) == ItemTakeStatus.Ready) commit(1); return; }
        var dialog = new AcceptDialog { Name = "InventoryQuantityDialog", Title = "Quantidade", Size = new(518, 324), Exclusive = true,
            Borderless = true, TransparentBg = true, Theme = owner.Theme };
        owner.AddChild(dialog); bool closed = false;
        void Close() { if (closed) return; closed = true; dialog.Hide(); dialog.QueueFree(); }
        dialog.Canceled += Close; dialog.CloseRequested += Close;
        var quantity = new QuantityTransfer { Name = "DragQuantity", Visible = false };
        dialog.AddChild(quantity); dialog.GetOkButton().Hide();
        quantity.Configure(available, "Transferir", q => current() && !closed ? check(q) : ItemTakeStatus.Unavailable);
        var canvas = new NativeInterfaceCanvas { Name = "InventoryQuantityCanvas", Role = "quantity", AvailableRegion = () => new Rect2(Vector2.Zero, dialog.Size) };
        dialog.AddChild(canvas); quantity.ConfigureClassicPopup(canvas, icon, Close); quantity.Hide();
        quantity.Requested = q => { if (!closed && current() && check(q) == ItemTakeStatus.Ready) { Close(); commit(q); } };
        dialog.PopupCentered();
    }
}
