using System;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private BarterWindow? _barterWindow;

    private void CloseBarterWindow()
    {
        if (_barterWindow == null) return;
        if (GodotObject.IsInstanceValid(_barterWindow))
        {
            _barterWindow.Hide();
            _barterWindow.QueueFree();
        }
        _barterWindow = null;
    }

    private bool CanOpenBarter(string npcKey) => _campaign?.InspectBarter(npcKey, _walker?.Moving == true) != null;

    private BarterWindow? OpenBarterWindow(string npcKey, string merchantName, Window dialogue)
    {
        var world = _campaign;
        if (world?.InspectBarter(npcKey, _walker?.Moving == true) is not { } market)
        {
            NavigationStatus($"{merchantName} não pode negociar agora.");
            return null;
        }
        CloseBarterWindow();
        dialogue.Hide();
        ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;

        BarterItemEntry Display(BarterStack item)
        {
            var text = world.InventoryPrototype(item.Map, item.Source) is { } prototype ? _objectText?.Resolve(prototype) : null;
            return new(item.Key, item.Source.Header.Pid, text?.Name ?? $"Item #{item.Source.Header.Pid}",
                text?.Description ?? "", item.Cost, item.Weight, item.Quantity, InventoryTexture(item.Map, item.Source));
        }
        var session = new BarterUiSession(merchantName, market, Display,
            (opened, given, received) => _campaign == world
                ? world.CommitBarter(opened, given, received, _walker?.Moving == true) : BarterTradeStatus.Refused,
            () => _campaign == world ? world.InspectBarter(npcKey, _walker?.Moving == true) : null);

        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));
        var dialog = new BarterWindow { Name = "BarterWindow", Size = size, Theme = _hud.GetChild<Control>(0).Theme };
        _barterWindow = dialog;
        _hud.AddChild(dialog);
        void BackToTalk()
        {
            if (_barterWindow != dialog) return;
            CloseBarterWindow();
            if (_campaign == world && GodotObject.IsInstanceValid(dialogue) && !dialogue.IsQueuedForDeletion()) dialogue.Popup();
        }
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        dialog.TalkRequested = BackToTalk;
        dialog.Confirmed += BackToTalk;
        dialog.Canceled += BackToTalk;
        dialog.CloseRequested += BackToTalk;
        dialog.TradeCompleted = evaluation =>
        {
            NavigationStatus(evaluation.Message);
            BindCharacter();
            UpdatePlayerOutfit();
            RefreshBag();
        };
        dialog.Bind(session);
        var (playerPos, merchantPos) = DialogueActorPositions(npcKey);
        dialog.ConfigureVisualContext(
            _camera?.GetWorld3D(),
            playerPos,
            merchantPos,
            _yaw,
            CameraPitch,
            _camera?.CullMask ?? 1u,
            CharacterAppearanceCatalog.For(world.Sheet),
            ResolvePlayerOutfitKind());
        PopupAboveHud(dialog, new Vector2(640, 480), 1.6f);
        return dialog;
    }
}
