using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Classic Fallout 2 Barter screen built around <c>vanilla:art/intrface/barter</c> (<c>barter.frm</c>, 640×191)
/// on a scalable 640×480 stage, matching <see cref="TempleSpeechWindow"/> chrome geometry:
/// left player bag, split wooden offer tables, right merchant stock, live <c>Barter</c> + <c>Salesman</c> valuation,
/// <c>CarryWeight</c> check, and classic <c>OFFER</c> / <c>TALK</c> controls.
/// </summary>
public partial class BarterWindow : AcceptDialog
{
    private const float BaseWidth = 640f;
    private const float BaseHeight = 480f;
    private const float DeckTop = 289f;

    private enum SelectionZone { None, PlayerInv, PlayerOffer, MerchantOffer, MerchantInv }

    private readonly Control _host = new() { Name = "BarterHost" };
    private readonly Control _stage = new() { Name = "BarterStage", Size = new Vector2(BaseWidth, BaseHeight) };
    private readonly ColorRect _upperBg = new()
    {
        Name = "BarterUpperBackdrop",
        Position = Vector2.Zero,
        Size = new Vector2(BaseWidth, DeckTop),
        Color = new Color(0.06f, 0.08f, 0.06f, 0.96f)
    };
    private readonly TextureRect _barterDeck = new()
    {
        Name = "BarterLowerChrome",
        Position = new Vector2(0, DeckTop),
        Size = new Vector2(BaseWidth, 191),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    // Upper inspection & negotiation console (y = 0..289)
    private readonly Label _headerLabel = new()
    {
        Name = "BarterHeaderLabel",
        Position = new Vector2(18, 12),
        Size = new Vector2(460, 24)
    };
    private readonly Label _skillBadge = new()
    {
        Name = "BarterSkillBadge",
        Position = new Vector2(18, 38),
        Size = new Vector2(604, 20)
    };
    private readonly TextureRect _itemArt = new()
    {
        Name = "BarterItemArt",
        Position = new Vector2(20, 70),
        Size = new Vector2(88, 88),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        TextureFilter = Control.TextureFilterEnum.Nearest
    };
    private readonly RichTextLabel _itemDetails = new()
    {
        Name = "BarterItemDetails",
        BbcodeEnabled = false,
        Position = new Vector2(118, 68),
        Size = new Vector2(502, 92)
    };
    private readonly Label _balanceBar = new()
    {
        Name = "BarterBalanceBar",
        Position = new Vector2(18, 170),
        Size = new Vector2(604, 24)
    };
    private readonly Label _weightBar = new()
    {
        Name = "BarterWeightBar",
        Position = new Vector2(18, 196),
        Size = new Vector2(604, 20)
    };
    private readonly Label _statusLabel = new()
    {
        Name = "BarterStatusLabel",
        Position = new Vector2(18, 220),
        Size = new Vector2(604, 34),
        AutowrapMode = TextServer.AutowrapMode.WordSmart
    };
    private readonly Button _moveOneBtn = new() { Name = "BarterMoveOne", Text = "Mover 1", Position = new Vector2(18, 257), Size = new Vector2(92, 24), Disabled = true };
    private readonly Button _moveFiveBtn = new() { Name = "BarterMoveFive", Text = "Mover 5", Position = new Vector2(116, 257), Size = new Vector2(92, 24), Disabled = true };
    private readonly Button _moveAllBtn = new() { Name = "BarterMoveAll", Text = "Mover pilha", Position = new Vector2(214, 257), Size = new Vector2(110, 24), Disabled = true };
    private readonly Button _clearBtn = new() { Name = "BarterClear", Text = "Limpar mesa", Position = new Vector2(334, 257), Size = new Vector2(116, 24) };
    private readonly Button _closeBtn = new() { Name = "BarterCloseTop", Text = "×", Position = new Vector2(604, 8), Size = new Vector2(28, 22), TooltipText = "Voltar ao diálogo (Esc)" };

    // Lower classic barter.frm regions (640x191 at y = DeckTop)
    private readonly Label _playerTotalCrt = new()
    {
        Name = "BarterPlayerTotal",
        Position = new Vector2(18, DeckTop + 30),
        Size = new Vector2(58, 96),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        AutowrapMode = TextServer.AutowrapMode.WordSmart
    };
    private readonly Label _merchantTotalCrt = new()
    {
        Name = "BarterMerchantTotal",
        Position = new Vector2(562, DeckTop + 30),
        Size = new Vector2(58, 96),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        AutowrapMode = TextServer.AutowrapMode.WordSmart
    };
    private readonly ItemList _playerInvList = new() { Name = "BarterPlayerInv", Position = new Vector2(98, DeckTop + 22), Size = new Vector2(84, 154), AllowReselect = true };
    private readonly ItemList _playerOfferList = new() { Name = "BarterPlayerOffer", Position = new Vector2(238, DeckTop + 14), Size = new Vector2(82, 162), AllowReselect = true };
    private readonly ItemList _merchantOfferList = new() { Name = "BarterMerchantOffer", Position = new Vector2(322, DeckTop + 14), Size = new Vector2(82, 162), AllowReselect = true };
    private readonly ItemList _merchantInvList = new() { Name = "BarterMerchantInv", Position = new Vector2(456, DeckTop + 22), Size = new Vector2(84, 154), AllowReselect = true };
    private readonly Button _offerButton = new() { Name = "BarterOfferButton", Position = new Vector2(20, DeckTop + 136), Size = new Vector2(58, 48), TooltipText = "Confirmar proposta (OFFER)" };
    private readonly Button _talkButton = new() { Name = "BarterTalkButton", Position = new Vector2(562, DeckTop + 136), Size = new Vector2(58, 48), TooltipText = "Voltar ao diálogo (TALK)" };

    private BarterUiSession? _session;
    private SelectionZone _zone = SelectionZone.None;
    private string _selectedKey = "";
    private BarterEvaluation? _lastEval;

    public Action<string>? UiSfxRequested;
    public Action? TalkRequested;
    public Action<BarterEvaluation>? TradeCompleted;

    public bool HasClassicBarterArt => _barterDeck.Texture != null;
    public long PlayerOfferTotal => _lastEval?.PlayerOfferValue ?? 0;
    public long MerchantOfferTotal => _lastEval?.MerchantOfferValue ?? 0;
    public BarterTradeStatus LastStatus { get; private set; } = BarterTradeStatus.EmptyOffer;
    public string StatusText => _statusLabel.Text;
    public int PlayerInventoryCount => _session?.PlayerInventory.Sum(i => i.Quantity) ?? 0;
    public int MerchantInventoryCount => _session?.MerchantInventory.Sum(i => i.Quantity) ?? 0;
    public int PlayerOfferCount => _session?.PlayerOffer.Sum(i => i.Quantity) ?? 0;
    public int MerchantOfferCount => _session?.MerchantOffer.Sum(i => i.Quantity) ?? 0;
    public bool ReadableLayout =>
        _playerInvList.GetGlobalRect().Size is { X: >= 64, Y: >= 120 }
        && _merchantInvList.GetGlobalRect().Size is { X: >= 64, Y: >= 120 }
        && _offerButton.GetGlobalRect().Size is { X: >= 40, Y: >= 32 };

    public override void _Ready()
    {
        Title = "Escambo";
        Borderless = true;
        Unresizable = true;
        Exclusive = true;
        Transient = true;
        MinSize = new Vector2I(640, 480);
        if (Size.X < 640 || Size.Y < 480) Size = new Vector2I(896, 672);
        TransparentBg = true;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_border", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_unfocused_border", new StyleBoxEmpty());
        GetOkButton().Hide();

        _host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _host.Resized += LayoutStage;
        SizeChanged += LayoutStage;
        AddChild(_host);
        _host.AddChild(_stage);

        _stage.AddChild(_upperBg);
        LoadClassicDeckArt();
        _stage.AddChild(_barterDeck);

        StyleLabel(_headerLabel, new Color("8df596"), 13);
        StyleLabel(_skillBadge, new Color("b9dcb6"), 10);
        StyleLabel(_balanceBar, new Color("f0e292"), 11);
        StyleLabel(_weightBar, new Color("9ad4a8"), 10);
        StyleLabel(_statusLabel, new Color("d6f4cf"), 10);
        StyleLabel(_playerTotalCrt, new Color("68f074"), 11);
        StyleLabel(_merchantTotalCrt, new Color("68f074"), 11);
        _itemDetails.AddThemeFontSizeOverride("normal_font_size", 10);
        _itemDetails.AddThemeColorOverride("default_color", new Color("c8ecc4"));

        _stage.AddChild(_headerLabel);
        _stage.AddChild(_skillBadge);
        _stage.AddChild(_itemArt);
        _stage.AddChild(_itemDetails);
        _stage.AddChild(_balanceBar);
        _stage.AddChild(_weightBar);
        _stage.AddChild(_statusLabel);

        _stage.AddChild(_moveOneBtn);
        _stage.AddChild(_moveFiveBtn);
        _stage.AddChild(_moveAllBtn);
        _stage.AddChild(_clearBtn);
        _stage.AddChild(_closeBtn);

        _stage.AddChild(_playerTotalCrt);
        _stage.AddChild(_merchantTotalCrt);

        ConfigureList(_playerInvList, new Color(0.05f, 0.08f, 0.06f, 0.88f));
        ConfigureList(_playerOfferList, new Color(0.14f, 0.10f, 0.06f, 0.72f));
        ConfigureList(_merchantOfferList, new Color(0.14f, 0.10f, 0.06f, 0.72f));
        ConfigureList(_merchantInvList, new Color(0.05f, 0.08f, 0.06f, 0.88f));
        _stage.AddChild(_playerInvList);
        _stage.AddChild(_playerOfferList);
        _stage.AddChild(_merchantOfferList);
        _stage.AddChild(_merchantInvList);

        MakeHotspot(_offerButton, HasClassicBarterArt ? "" : "OFFER");
        MakeHotspot(_talkButton, HasClassicBarterArt ? "" : "TALK");
        _stage.AddChild(_offerButton);
        _stage.AddChild(_talkButton);

        _playerInvList.ItemSelected += idx => SelectFrom(SelectionZone.PlayerInv, (int)idx);
        _playerInvList.ItemActivated += idx => { SelectFrom(SelectionZone.PlayerInv, (int)idx); MoveSelected(1); };
        _playerOfferList.ItemSelected += idx => SelectFrom(SelectionZone.PlayerOffer, (int)idx);
        _playerOfferList.ItemActivated += idx => { SelectFrom(SelectionZone.PlayerOffer, (int)idx); MoveSelected(1); };
        _merchantOfferList.ItemSelected += idx => SelectFrom(SelectionZone.MerchantOffer, (int)idx);
        _merchantOfferList.ItemActivated += idx => { SelectFrom(SelectionZone.MerchantOffer, (int)idx); MoveSelected(1); };
        _merchantInvList.ItemSelected += idx => SelectFrom(SelectionZone.MerchantInv, (int)idx);
        _merchantInvList.ItemActivated += idx => { SelectFrom(SelectionZone.MerchantInv, (int)idx); MoveSelected(1); };

        _moveOneBtn.Pressed += () => MoveSelected(1);
        _moveFiveBtn.Pressed += () => MoveSelected(5);
        _moveAllBtn.Pressed += () => MoveSelected(int.MaxValue);
        _clearBtn.Pressed += PressClear;
        _offerButton.Pressed += PressOffer;
        _talkButton.Pressed += PressTalk;
        _closeBtn.Pressed += PressTalk;

        WindowInput += input =>
        {
            if (input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape })
            {
                SetInputAsHandled();
                PressTalk();
            }
        };

        CallDeferred(nameof(LayoutStage));
    }

    internal void Bind(BarterUiSession session)
    {
        _session = session;
        _zone = SelectionZone.None;
        _selectedKey = "";
        RefreshAll();
    }

    public void PressOffer()
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(FalloutRemake.Import.AmbientAudioCatalog.UiBarterConfirm);
        BarterEvaluation result = _session.ConfirmOffer();

        RefreshAll(overrideMessage: result.Message);
        LastStatus = result.Status;
        if (result.Status == BarterTradeStatus.Ready)
            TradeCompleted?.Invoke(result);
    }

    public void PressClear()
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(FalloutRemake.Import.AmbientAudioCatalog.UiButtonPress);
        _session.ClearOffers();
        RefreshAll();
    }

    public void PressTalk()
    {
        UiSfxRequested?.Invoke(FalloutRemake.Import.AmbientAudioCatalog.UiButtonRelease);
        _session?.ClearOffers();
        TalkRequested?.Invoke();
        EmitSignal(SignalName.Canceled);
    }

    public bool SelectPlayerItem(string key) => SelectByKey(SelectionZone.PlayerInv, key);
    public bool SelectMerchantItem(string key) => SelectByKey(SelectionZone.MerchantInv, key);
    public bool MoveSelected(int amount)
    {
        if (_session == null || string.IsNullOrEmpty(_selectedKey)) return false;
        UiSfxRequested?.Invoke(FalloutRemake.Import.AmbientAudioCatalog.UiButtonPress);
        bool moved = _zone switch
        {
            SelectionZone.PlayerInv => _session.MovePlayerToOffer(_selectedKey, amount),
            SelectionZone.PlayerOffer => _session.ReturnPlayerFromOffer(_selectedKey, amount),
            SelectionZone.MerchantInv => _session.MoveMerchantToOffer(_selectedKey, amount),
            SelectionZone.MerchantOffer => _session.ReturnMerchantFromOffer(_selectedKey, amount),
            _ => false
        };
        if (moved) RefreshAll();
        return moved;
    }

    private bool SelectByKey(SelectionZone zone, string key)
    {
        if (_session == null) return false;
        IReadOnlyList<BarterItemEntry> list = ListFor(zone);
        int idx = -1;
        for (int i = 0; i < list.Count; i++) if (list[i].Key == key) { idx = i; break; }
        if (idx < 0) return false;
        SelectFrom(zone, idx);
        return true;
    }

    private void SelectFrom(SelectionZone zone, int index)
    {
        if (_session == null) return;
        IReadOnlyList<BarterItemEntry> items = ListFor(zone);
        if (index < 0 || index >= items.Count) return;
        _zone = zone;
        _selectedKey = items[index].Key;
        ShowItem(items[index], zone is SelectionZone.MerchantInv or SelectionZone.MerchantOffer);
        UpdateTransferButtons(items[index]);
    }

    private IReadOnlyList<BarterItemEntry> ListFor(SelectionZone zone) => _session == null ? Array.Empty<BarterItemEntry>() : zone switch
    {
        SelectionZone.PlayerInv => _session.PlayerInventory,
        SelectionZone.PlayerOffer => _session.PlayerOffer,
        SelectionZone.MerchantOffer => _session.MerchantOffer,
        SelectionZone.MerchantInv => _session.MerchantInventory,
        _ => Array.Empty<BarterItemEntry>()
    };

    private void RefreshAll(string? overrideMessage = null)
    {
        if (_session == null) return;
        _lastEval = _session.Evaluate();
        BarterEvaluation eval = _lastEval;
        LastStatus = eval.Status;

        _headerLabel.Text = $"ESCAMBO · {_session.MerchantName.ToUpperInvariant()}";
        string salesmanTag = eval.HasSalesmanPerk ? " + Salesman (+20)" : "";
        _skillBadge.Text = $"Perícia Barter: {eval.EffectivePlayerBarter}%{salesmanTag} · Mercador: {eval.EffectiveMerchantBarter}% · Fator: {eval.PriceFactor:0.00}×";
        _balanceBar.Text = $"Sua oferta: ${eval.PlayerOfferValue}   |   Oferta de {_session.MerchantName}: ${eval.MerchantOfferValue}   |   Tampas: ${_session.PlayerCaps}";
        string sign = eval.PlayerWeightDelta > 0 ? "+" : "";
        _weightBar.Text = $"Carga: {_session.PlayerCurrentWeight} → {eval.ResultingPlayerWeight} / {eval.PlayerCapacity} lbs ({sign}{eval.PlayerWeightDelta} lbs)";
        _statusLabel.Text = overrideMessage ?? eval.Message;

        _playerTotalCrt.Text = $"VOCÊ\n${eval.PlayerOfferValue}\n\nCAPS\n{_session.PlayerCaps}";
        _merchantTotalCrt.Text = $"LOJA\n${eval.MerchantOfferValue}\n\nCAPS\n{_session.MerchantCaps}";

        Populate(_playerInvList, _session.PlayerInventory, isMerchantSide: false);
        Populate(_playerOfferList, _session.PlayerOffer, isMerchantSide: false);
        Populate(_merchantOfferList, _session.MerchantOffer, isMerchantSide: true);
        Populate(_merchantInvList, _session.MerchantInventory, isMerchantSide: true);

        _offerButton.Disabled = !_session.CanTrade;
        _clearBtn.Disabled = _session.PlayerOffer.Count == 0 && _session.MerchantOffer.Count == 0;

        // Re-sync selected item if still present in its zone
        BarterItemEntry? stillThere = ListFor(_zone).FirstOrDefault(i => i.Key == _selectedKey);
        if (stillThere != null)
        {
            ShowItem(stillThere, _zone is SelectionZone.MerchantInv or SelectionZone.MerchantOffer);
            UpdateTransferButtons(stillThere);
        }
        else
        {
            _itemArt.Texture = null;
            _itemDetails.Text = "Clique em um item (ou duplo-clique para mover 1 unidade) em qualquer coluna.";
            _moveOneBtn.Disabled = _moveFiveBtn.Disabled = _moveAllBtn.Disabled = true;
        }
    }

    private void Populate(ItemList control, IReadOnlyList<BarterItemEntry> items, bool isMerchantSide)
    {
        control.Clear();
        foreach (BarterItemEntry item in items)
        {
            long unitVal = isMerchantSide ? _session!.UnitBuyValue(item) : _session!.UnitSellValue(item);
            bool approximate = isMerchantSide && !item.IsCaps;
            string price = approximate ? $"≈ ${unitVal}" : $"${unitVal}";
            string label = item.Quantity > 1 ? $"{item.Name} x{item.Quantity} ({price})" : $"{item.Name} ({price})";
            int idx = control.AddItem(label, item.Icon);
            control.SetItemTooltip(idx, $"{item.Name} · Valor unitário: {price} · Peso: {item.UnitWeight} lbs · Qtd: {item.Quantity}");
        }
    }

    private void ShowItem(BarterItemEntry item, bool isMerchantSide)
    {
        _itemArt.Texture = item.Icon;
        long unitVal = isMerchantSide ? _session!.UnitBuyValue(item) : _session!.UnitSellValue(item);
        string side = isMerchantSide && !item.IsCaps ? "Preço unitário estimado" : "Valor unitário";
        _itemDetails.Text = $"{item.Name} (x{item.Quantity})\n{side}: ${unitVal} cada (base ${item.BaseCost}) · Peso: {item.UnitWeight} lbs\n{item.Description}";
    }

    private void UpdateTransferButtons(BarterItemEntry item)
    {
        bool toOffer = _zone is SelectionZone.PlayerInv or SelectionZone.MerchantInv;
        _moveOneBtn.Text = toOffer ? "Ofertar 1" : "Devolver 1";
        _moveFiveBtn.Text = toOffer ? "Ofertar 5" : "Devolver 5";
        _moveAllBtn.Text = toOffer ? "Ofertar pilha" : "Devolver pilha";
        _moveOneBtn.Disabled = item.Quantity < 1;
        _moveFiveBtn.Disabled = item.Quantity < 2;
        _moveAllBtn.Disabled = item.Quantity < 1;
    }

    private void LoadClassicDeckArt()
    {
        try
        {
            OriginalUiSprite sprite = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/barter");
            _barterDeck.Texture = sprite.Texture;
        }
        catch (Exception)
        {
            _barterDeck.Texture = null;
        }
    }

    private static void ConfigureList(ItemList list, Color bg)
    {
        list.FixedIconSize = new Vector2I(24, 24);
        list.AddThemeFontSizeOverride("font_size", 9);
        list.AddThemeColorOverride("font_color", new Color("b8f0b8"));
        list.AddThemeColorOverride("font_selected_color", new Color("fff1a8"));
        var box = new StyleBoxFlat { BgColor = bg, BorderColor = new Color("2f4a33"), BorderWidthTop = 1, BorderWidthBottom = 1, BorderWidthLeft = 1, BorderWidthRight = 1 };
        list.AddThemeStyleboxOverride("panel", box);
    }

    private static void StyleLabel(Label label, Color color, int size)
    {
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeFontSizeOverride("font_size", size);
    }

    private static void MakeHotspot(Button button, string fallbackText)
    {
        button.Text = fallbackText;
        button.Flat = string.IsNullOrEmpty(fallbackText);
        if (button.Flat)
        {
            var empty = new StyleBoxEmpty();
            button.AddThemeStyleboxOverride("normal", empty);
            button.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.55f, 0.95f, 0.55f, 0.14f) });
            button.AddThemeStyleboxOverride("pressed", new StyleBoxFlat { BgColor = new Color(0.95f, 0.35f, 0.25f, 0.22f) });
        }
    }

    private void LayoutStage()
    {
        Vector2 avail = _host.Size;
        if (avail.X < 64 || avail.Y < 64) avail = new Vector2(Size.X, Size.Y);
        float scale = Math.Clamp(MathF.Min(avail.X / BaseWidth, avail.Y / BaseHeight), 0.75f, 2.0f);
        _stage.Scale = new Vector2(scale, scale);
        _stage.Position = (avail - new Vector2(BaseWidth, BaseHeight) * scale) * 0.5f;
    }
}
