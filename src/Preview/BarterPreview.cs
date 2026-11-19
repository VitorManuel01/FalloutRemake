using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Hosts <see cref="BarterWindow"/> on <see cref="TemplePreview"/> and bridges classic Fallout 2 player inventory,
/// <see cref="Perks"/> (<c>Salesman</c>), <see cref="CarryWeight"/> and NPC trade stock to the Barter UI.
/// </summary>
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

    /// <summary>Opens the classic Barter window for a merchant session (or builds an Arroyo trader session from the live player state).</summary>
    private BarterWindow? OpenBarterWindow(IBarterUiSession? customSession = null, string merchantName = "Mercador de Arroyo")
    {
        if (_campaign == null) return null;
        CloseBarterWindow();
        ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;

        IBarterUiSession session = customSession ?? BuildArroyoTraderSession(merchantName);
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));

        var dialog = new BarterWindow { Name = "BarterWindow", Size = size, Theme = _hud.GetChild<Control>(0).Theme };
        _barterWindow = dialog;
        _hud.AddChild(dialog);
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        dialog.TalkRequested = CloseBarterWindow;
        dialog.Confirmed += CloseBarterWindow;
        dialog.Canceled += CloseBarterWindow;
        dialog.CloseRequested += CloseBarterWindow;
        dialog.TradeCompleted = eval => NavigationStatus(eval.Message);
        dialog.Bind(session);
        dialog.PopupCenteredClamped(size, 0.92f);
        return dialog;
    }

    private PreviewBarterSession BuildArroyoTraderSession(string merchantName, bool canTrade = true, string? refusalReason = null)
    {
        var playerItems = new List<BarterItemEntry>();
        long externalWeight = 0;
        if (_campaign != null)
        {
            foreach (CarriedItem carried in _campaign.Carried)
            {
                Prototype? proto = _campaign.InventoryPrototype(carried.Map, carried.Source);
                PrototypeText? txt = OriginalText(carried.Source);
                int cost = PreviewBarterSession.ReadPrototypeBaseCost(proto);
                long weight = proto != null ? CarryWeight.UnitWeight(proto, carried.Source) ?? 0 : 0;
                bool isCaps = carried.Source.Header.Pid == PreviewBarterSession.CapsPid;
                playerItems.Add(new BarterItemEntry(
                    Key: carried.Source.Key,
                    Pid: carried.Source.Header.Pid,
                    Name: txt?.Name ?? $"Item #{carried.Source.Header.Pid}",
                    Description: txt?.Description ?? "",
                    BaseCost: isCaps ? 1 : cost,
                    UnitWeight: weight,
                    Quantity: carried.Quantity,
                    IsCaps: isCaps,
                    Icon: InventoryTexture(carried.Map, carried.Source)));
            }
        }

        // Standard Arroyo barter stock (Healing Powder, Xander Root, Broc Flower, Flint, Spear, Caps)
        // used when trading with Arroyo villagers before Codex's Runtime/Barter inventory tables attach.
        var merchantItems = new List<BarterItemEntry>
        {
            new("merchant_caps", PreviewBarterSession.CapsPid, "Money", "Legal tender for the world of the wastes.", 1, 0, 120, IsCaps: true, Icon: ItemIconByPid(PreviewBarterSession.CapsPid)),
            new("merchant_hp", 273, "Healing Powder", "A very powerful healing magic crafted by Hakunin.", 45, 0, 3, Icon: ItemIconByPid(273)),
            new("merchant_flint", 278, "Flint", "A sharp stone used to improve tribal spears.", 30, 1, 1, Icon: ItemIconByPid(278)),
            new("merchant_xander", 272, "Xander Root", "The rare root that gives healing properties to Healing Powder.", 20, 0, 2, Icon: ItemIconByPid(272)),
            new("merchant_spear", 7, "Spear", "A razor-tipped tribal polearm.", 80, 4, 1, Icon: ItemIconByPid(7))
        };

        int playerBarter = _campaign?.Sheet.Skill(CharacterSkill.Barter) ?? 15;
        bool hasSalesman = _campaign != null && _campaign.Perks.Has(Perk.Salesman);
        int capacity = _campaign?.CarryCapacity ?? 150;

        return new PreviewBarterSession(
            merchantName: merchantName,
            playerItems: playerItems,
            merchantItems: merchantItems,
            playerBarterSkill: playerBarter,
            hasSalesmanPerk: hasSalesman,
            merchantBarterSkill: 35,
            playerNonTradableWeight: externalWeight,
            playerCapacity: capacity,
            canTrade: canTrade,
            refusalReason: refusalReason);
    }

    private Texture2D? ItemIconByPid(int pid)
    {
        if (_map == null || _campaign == null) return null;
        MapObject? sample = _map.AllObjects.FirstOrDefault(o => o.Header.Pid == pid);
        return sample != null ? InventoryTexture(_campaign.CurrentMap, sample) : null;
    }
}
