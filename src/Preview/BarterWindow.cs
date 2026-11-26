using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Authentic Fallout 2 Barter screen (640x480 classic stage):
/// - Upper half (y = 0..289): <c>hrp:art/intrface/hr_alltlk</c> vacuum-tube CRT bezel framing a live 3D world cutout
///   (or Talking Head when present) + perforated speaker reply/examine monitor with classic green font &amp; scroll arrows.
/// - Lower half (y = 289..480): <c>vanilla:art/intrface/barter</c> (<c>barter.frm</c>, 640x191) with player &amp; merchant
///   3D portraits, pure item sprite lists with white <c>xN</c> stack counters, drag-and-drop (with classic <c>movemult</c>
///   quantity popup for stacks), double-click quick move, 4 yellow scroll arrow pairs, weathered wooden offer tables with
///   live white <c>$0</c> totals, and classic <c>OFFER</c> / <c>TALK</c> red buttons.
/// </summary>
public partial class BarterWindow : AcceptDialog
{
    private const float BaseWidth = 640f;
    private const float BaseHeight = 480f;
    private const float DeckTop = 289f;
    private const string DragContext = "barter";

    private enum SelectionZone { None, PlayerInv, PlayerOffer, MerchantOffer, MerchantInv }

    private readonly Control _host = new() { Name = "BarterHost" };
    private readonly Control _stage = new() { Name = "BarterStage", Size = new Vector2(BaseWidth, BaseHeight) };

    // Upper classic Fallout 2 console (hr_alltlk.png + live 3D world cutout + speaker reply monitor)
    private readonly DialogueWorldCutoutView _worldCutout = new()
    {
        Name = "BarterWorldCutout",
        Position = new Vector2(126, 17),
        Size = new Vector2(TalkingHeadArt.HeadViewportWidth, TalkingHeadArt.HeadViewportHeight)
    };
    private readonly TextureRect _upperChrome = new()
    {
        Name = "BarterUpperChrome",
        Position = Vector2.Zero,
        Size = new Vector2(BaseWidth, BaseHeight),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
    private readonly RichTextLabel _replyMonitor = new()
    {
        Name = "BarterReplyMonitor",
        BbcodeEnabled = false,
        ScrollActive = true,
        FitContent = false,
        Position = new Vector2(140, 228),
        Size = new Vector2(370, 54)
    };
    private readonly TextureButton _replyUp = new() { Name = "BarterReplyUp", Position = new Vector2(515, 224), Size = new Vector2(23, 24), FocusMode = Control.FocusModeEnum.None };
    private readonly TextureButton _replyDown = new() { Name = "BarterReplyDown", Position = new Vector2(515, 255), Size = new Vector2(24, 25), FocusMode = Control.FocusModeEnum.None };

    // Lower classic barter.frm deck (640x191 at y = DeckTop)
    private readonly TextureRect _barterDeck = new()
    {
        Name = "BarterLowerChrome",
        Position = new Vector2(0, DeckTop),
        Size = new Vector2(BaseWidth, 191),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
    private readonly CharacterModelPreview _playerPortrait = new()
    {
        Name = "BarterPlayerPortrait",
        Position = new Vector2(19, DeckTop + 28),
        Size = new Vector2(56, 98),
        AutoRotate = false,
        MouseFilter = Control.MouseFilterEnum.Ignore,
        FocusMode = Control.FocusModeEnum.None
    };
    private readonly DialogueWorldCutoutView _merchantPortrait = new()
    {
        Name = "BarterMerchantPortrait",
        Position = new Vector2(565, DeckTop + 28),
        Size = new Vector2(56, 98),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    private readonly BarterSpriteColumn _playerInvList = new() { Name = "BarterPlayerInv", Position = new Vector2(101, DeckTop + 24), Size = new Vector2(81, 152) };
    private readonly BarterSpriteColumn _playerOfferList = new() { Name = "BarterPlayerOffer", Position = new Vector2(240, DeckTop + 14), Size = new Vector2(80, 148) };
    private readonly BarterSpriteColumn _merchantOfferList = new() { Name = "BarterMerchantOffer", Position = new Vector2(322, DeckTop + 14), Size = new Vector2(80, 148) };
    private readonly BarterSpriteColumn _merchantInvList = new() { Name = "BarterMerchantInv", Position = new Vector2(458, DeckTop + 24), Size = new Vector2(81, 152) };

    private readonly Label _playerOfferValueLabel = new()
    {
        Name = "BarterPlayerTotal",
        Text = "$0",
        Position = new Vector2(240, DeckTop + 166),
        Size = new Vector2(80, 16),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
    private readonly Label _merchantOfferValueLabel = new()
    {
        Name = "BarterMerchantTotal",
        Text = "$0",
        Position = new Vector2(322, DeckTop + 166),
        Size = new Vector2(80, 16),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    private readonly TextureRect _offerRedLed = new() { Name = "BarterOfferRedLed", Position = new Vector2(40, DeckTop + 162), Size = new Vector2(15, 16), MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = Control.TextureFilterEnum.Nearest };
    private readonly TextureRect _talkRedLed = new() { Name = "BarterTalkRedLed", Position = new Vector2(583, DeckTop + 161), Size = new Vector2(15, 16), MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = Control.TextureFilterEnum.Nearest };
    private readonly Button _offerButton = new() { Name = "BarterOfferButton", Position = new Vector2(20, DeckTop + 135), Size = new Vector2(56, 50), FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand, TooltipText = "Oferecer troca (OFFER)" };
    private readonly Button _talkButton = new() { Name = "BarterTalkButton", Position = new Vector2(564, DeckTop + 135), Size = new Vector2(56, 50), FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand, TooltipText = "Voltar ao diálogo (TALK)" };

    private BarterUiSession? _session;
    private SelectionZone _zone = SelectionZone.None;
    private string _selectedKey = "";
    private BarterEvaluation? _lastEval;
    private string _statusText = "";

    public Action<string>? UiSfxRequested;
    public Action? TalkRequested;
    public Action<BarterEvaluation>? TradeCompleted;

    public bool HasClassicBarterArt => _barterDeck.Texture != null && _upperChrome.Texture != null;
    public bool HasWorldCutout => _worldCutout.HasWorld && _worldCutout.Visible;
    public long PlayerOfferTotal => _lastEval?.PlayerOfferValue ?? 0;
    public long MerchantOfferTotal => _lastEval?.MerchantOfferValue ?? 0;
    public BarterTradeStatus LastStatus { get; private set; } = BarterTradeStatus.EmptyOffer;
    public string StatusText => _statusText;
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

        // Layer 1: Live 3D world cutout behind the rounded CRT aperture of hr_alltlk.png
        _stage.AddChild(_worldCutout);

        // Layer 2: Upper Fallout 2 tube-amp/speaker console (hr_alltlk.png) & lower barter.frm console
        LoadClassicArt();
        _stage.AddChild(_upperChrome);
        _stage.AddChild(_barterDeck);

        // Layer 3: Speaker reply / item-examine CRT monitor + scroll arrows
        ClassicUiFonts.Apply(_replyMonitor, 101);
        _replyMonitor.AddThemeColorOverride("default_color", ClassicUiFonts.Green);
        _replyMonitor.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _stage.AddChild(_replyMonitor);

        _replyUp.TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_up1").Texture;
        _replyUp.TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_up2").Texture;
        _replyUp.Pressed += () => ScrollReply(-24);
        _stage.AddChild(_replyUp);

        _replyDown.TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_down1").Texture;
        _replyDown.TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_down2").Texture;
        _replyDown.Pressed += () => ScrollReply(24);
        _stage.AddChild(_replyDown);

        // Layer 4: Far-left Player 3D portrait & Far-right Merchant 3D portrait
        _stage.AddChild(_playerPortrait);
        _stage.AddChild(_merchantPortrait);

        // Layer 5: 4 Classic Sprite Columns (Player Inv, Left Wood Table, Right Wood Table, Merchant Inv)
        WireColumn(_playerInvList, SelectionZone.PlayerInv, SelectionZone.PlayerOffer);
        WireColumn(_playerOfferList, SelectionZone.PlayerOffer, SelectionZone.PlayerInv);
        WireColumn(_merchantOfferList, SelectionZone.MerchantOffer, SelectionZone.MerchantInv);
        WireColumn(_merchantInvList, SelectionZone.MerchantInv, SelectionZone.MerchantOffer);
        _stage.AddChild(_playerInvList);
        _stage.AddChild(_playerOfferList);
        _stage.AddChild(_merchantOfferList);
        _stage.AddChild(_merchantInvList);

        // Layer 6: 4 yellow scroll arrow pairs (matching original FO2 barter layout)
        AddScrollArrows(_playerInvList, new Vector2(191, DeckTop + 56), new Vector2(22, 23));
        AddScrollArrows(_playerOfferList, new Vector2(211, DeckTop + 120), new Vector2(18, 20));
        AddScrollArrows(_merchantOfferList, new Vector2(409, DeckTop + 120), new Vector2(18, 20));
        AddScrollArrows(_merchantInvList, new Vector2(424, DeckTop + 56), new Vector2(22, 23));

        // Layer 7: Classic white $0 totals at bottom of the left & right wooden tables
        StyleDollarTotal(_playerOfferValueLabel);
        StyleDollarTotal(_merchantOfferValueLabel);
        _stage.AddChild(_playerOfferValueLabel);
        _stage.AddChild(_merchantOfferValueLabel);

        // Layer 8: OFFER & TALK red LED buttons & transparent hotspots
        var redUp = ClassicInterfaceAssets.Get("button.red.normal").Texture;
        var redDn = ClassicInterfaceAssets.Get("button.red.pressed").Texture;
        _offerRedLed.Texture = redUp;
        _talkRedLed.Texture = redUp;
        _stage.AddChild(_offerRedLed);
        _stage.AddChild(_talkRedLed);

        MakeHotspot(_offerButton, HasClassicBarterArt ? "" : "OFFER");
        MakeHotspot(_talkButton, HasClassicBarterArt ? "" : "TALK");
        _offerButton.ButtonDown += () => _offerRedLed.Texture = redDn;
        _offerButton.ButtonUp += () => _offerRedLed.Texture = redUp;
        _offerButton.MouseExited += () => { if (!Input.IsMouseButtonPressed(MouseButton.Left)) _offerRedLed.Texture = redUp; };
        _talkButton.ButtonDown += () => _talkRedLed.Texture = redDn;
        _talkButton.ButtonUp += () => _talkRedLed.Texture = redUp;
        _talkButton.MouseExited += () => { if (!Input.IsMouseButtonPressed(MouseButton.Left)) _talkRedLed.Texture = redUp; };
        _offerButton.Pressed += PressOffer;
        _talkButton.Pressed += PressTalk;
        _stage.AddChild(_offerButton);
        _stage.AddChild(_talkButton);

        WindowInput += input =>
        {
            if (input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape })
            {
                if (GuiIsDragging()) { GuiCancelDrag(); SetInputAsHandled(); return; }
                SetInputAsHandled();
                PressTalk();
            }
        };

        CallDeferred(nameof(LayoutStage));
    }

    public void ConfigureVisualContext(
        World3D? world3D,
        Vector3 playerPos,
        Vector3 merchantPos,
        float yaw,
        float pitch,
        uint cullMask,
        CharacterAppearance? playerAppearance,
        PlayerOutfitKind playerOutfit = PlayerOutfitKind.Tribal)
    {
        if (playerAppearance != null && playerAppearance.Ready)
            _playerPortrait.SetAppearance(playerAppearance, playerOutfit);
        else
            _playerPortrait.SetOutfit(playerOutfit);
        _worldCutout.Configure(world3D, playerPos, merchantPos, yaw, pitch, cullMask);
        _worldCutout.Visible = _worldCutout.HasWorld;
        // Far-right merchant CRT frames the live 3D merchant actor tightly, just like original Fallout 2.
        _merchantPortrait.Configure(world3D, merchantPos, merchantPos, yaw, pitch, cullMask, orthoSizeOverride: 1.85f, supersample: 2);
        _merchantPortrait.Visible = _merchantPortrait.HasWorld;
    }

    public void SetPlayerOutfit(PlayerOutfitKind outfit) => _playerPortrait.SetOutfit(outfit);

    internal void Bind(BarterUiSession session)
    {
        _session = session;
        _zone = SelectionZone.None;
        _selectedKey = "";
        RefreshAll(overrideMessage: $"Negociando com {session.MerchantName}. Arraste itens para as mesas de madeira ou dê duplo clique para mover.");
    }

    public void PressOffer()
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiBarterConfirm);
        BarterEvaluation result = _session.ConfirmOffer();
        RefreshAll(overrideMessage: result.Message);
        LastStatus = result.Status;
        if (result.Status == BarterTradeStatus.Ready)
            TradeCompleted?.Invoke(result);
    }

    public void PressClear()
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonPress);
        _session.ClearOffers();
        RefreshAll();
    }

    public void PressTalk()
    {
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonRelease);
        _session?.ClearOffers();
        TalkRequested?.Invoke();
        EmitSignal(SignalName.Canceled);
    }

    public bool SelectPlayerItem(string key) => SelectByKey(SelectionZone.PlayerInv, key);
    public bool SelectMerchantItem(string key) => SelectByKey(SelectionZone.MerchantInv, key);

    public bool MoveSelected(int amount)
    {
        if (_session == null || string.IsNullOrEmpty(_selectedKey)) return false;
        return MoveItem(_zone, _selectedKey, amount);
    }

    private bool MoveItem(SelectionZone fromZone, string key, int amount)
    {
        if (_session == null || string.IsNullOrEmpty(key) || amount <= 0) return false;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonPress);
        bool moved = fromZone switch
        {
            SelectionZone.PlayerInv => _session.MovePlayerToOffer(key, amount),
            SelectionZone.PlayerOffer => _session.ReturnPlayerFromOffer(key, amount),
            SelectionZone.MerchantInv => _session.MoveMerchantToOffer(key, amount),
            SelectionZone.MerchantOffer => _session.ReturnMerchantFromOffer(key, amount),
            _ => false
        };
        if (moved) RefreshAll();
        return moved;
    }

    private void WireColumn(BarterSpriteColumn column, SelectionZone zone, SelectionZone counterpartZone)
    {
        string zoneTag = zone.ToString();
        string counterpartTag = counterpartZone.ToString();
        column.DragData = key => InventoryDragData.Create(DragContext, zoneTag, key);
        column.Accepts = data => InventoryDragData.Read(data, DragContext, out string src, out _) && src == counterpartTag;
        column.Dropped = data =>
        {
            if (!InventoryDragData.Read(data, DragContext, out string src, out string key) || src != counterpartTag) return;
            BarterItemEntry? entry = ListFor(counterpartZone).FirstOrDefault(i => i.Key == key);
            if (entry == null) return;
            if (entry.Quantity <= 1)
            {
                MoveItem(counterpartZone, key, 1);
                return;
            }
            InventoryQuantityPopup.Open(
                this,
                entry.Quantity,
                () => GodotObject.IsInstanceValid(this) && Visible && _session != null,
                q => q >= 1 && q <= entry.Quantity ? ItemTakeStatus.Ready : ItemTakeStatus.InvalidQuantity,
                q => MoveItem(counterpartZone, key, q),
                entry.Icon);
        };
        column.Selected = key => SelectByKey(zone, key);
        column.Activated = (key, shiftHeld) =>
        {
            if (!SelectByKey(zone, key)) return;
            BarterItemEntry? entry = ListFor(zone).FirstOrDefault(i => i.Key == key);
            if (entry == null) return;
            if (shiftHeld || entry.Quantity <= 1)
                MoveItem(zone, key, entry.Quantity);
            else
                MoveItem(zone, key, 1);
        };
        column.RightClicked = key =>
        {
            if (!SelectByKey(zone, key)) return;
            BarterItemEntry? entry = ListFor(zone).FirstOrDefault(i => i.Key == key);
            if (entry != null) ShowItemDetails(entry, zone is SelectionZone.MerchantInv or SelectionZone.MerchantOffer);
        };
    }

    private void AddScrollArrows(BarterSpriteColumn list, Vector2 at, Vector2 buttonSize)
    {
        TextureButton Make(string suffix, Vector2 pos, string prefix, int dir)
        {
            var btn = new TextureButton
            {
                Name = list.Name + suffix,
                Position = pos,
                Size = buttonSize,
                IgnoreTextureSize = true,
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                TextureFilter = Control.TextureFilterEnum.Nearest,
                TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + prefix + "out").Texture,
                TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + prefix + "in").Texture,
                TextureDisabled = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + prefix + "ds").Texture
            };
            _stage.AddChild(btn);
            btn.Pressed += () =>
            {
                UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonPress);
                list.ScrollVertical += dir * 50;
            };
            return btn;
        }
        var up = Make("Up", at, "invup", -1);
        var down = Make("Down", at + new Vector2(0, buttonSize.Y + 2), "invdn", 1);
        void Sync()
        {
            var bar = list.GetVScrollBar();
            up.Disabled = bar.Value <= bar.MinValue + 0.5;
            down.Disabled = bar.Value + bar.Page >= bar.MaxValue - 0.5;
        }
        list.GetVScrollBar().ValueChanged += _ => Sync();
        list.GetVScrollBar().Changed += Sync;
        Sync();
    }

    private bool SelectByKey(SelectionZone zone, string key)
    {
        if (_session == null) return false;
        BarterItemEntry? entry = ListFor(zone).FirstOrDefault(i => i.Key == key);
        if (entry == null) return false;
        _zone = zone;
        _selectedKey = key;
        SyncSelectionHighlight();
        ShowItemDetails(entry, zone is SelectionZone.MerchantInv or SelectionZone.MerchantOffer);
        return true;
    }

    private void SyncSelectionHighlight()
    {
        _playerInvList.SetSelectedKey(_zone == SelectionZone.PlayerInv ? _selectedKey : null);
        _playerOfferList.SetSelectedKey(_zone == SelectionZone.PlayerOffer ? _selectedKey : null);
        _merchantOfferList.SetSelectedKey(_zone == SelectionZone.MerchantOffer ? _selectedKey : null);
        _merchantInvList.SetSelectedKey(_zone == SelectionZone.MerchantInv ? _selectedKey : null);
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
        _statusText = overrideMessage ?? eval.Message;

        _playerOfferValueLabel.Text = $"${eval.PlayerOfferValue}";
        _merchantOfferValueLabel.Text = $"${eval.MerchantOfferValue}";

        _playerInvList.Refresh(BuildCells(_session.PlayerInventory, isMerchantSide: false), _zone == SelectionZone.PlayerInv ? _selectedKey : null);
        _playerOfferList.Refresh(BuildCells(_session.PlayerOffer, isMerchantSide: false), _zone == SelectionZone.PlayerOffer ? _selectedKey : null);
        _merchantOfferList.Refresh(BuildCells(_session.MerchantOffer, isMerchantSide: true), _zone == SelectionZone.MerchantOffer ? _selectedKey : null);
        _merchantInvList.Refresh(BuildCells(_session.MerchantInventory, isMerchantSide: true), _zone == SelectionZone.MerchantInv ? _selectedKey : null);

        _offerButton.Disabled = !_session.CanTrade;

        string weightLine = $"Carga: {eval.ResultingPlayerWeight}/{eval.PlayerCapacity} lbs · Tampas: ${_session.PlayerCaps}";
        _replyMonitor.Text = string.IsNullOrWhiteSpace(_statusText) ? weightLine : $"{_statusText}\n{weightLine}";
        if (_replyMonitor.GetVScrollBar() is { } bar) bar.Value = 0;
    }

    private IEnumerable<BarterSpriteCell> BuildCells(IReadOnlyList<BarterItemEntry> items, bool isMerchantSide)
    {
        foreach (BarterItemEntry item in items)
        {
            long unitVal = isMerchantSide ? _session!.UnitBuyValue(item) : _session!.UnitSellValue(item);
            bool approx = isMerchantSide && !item.IsCaps;
            string price = approx ? $"≈${unitVal}" : $"${unitVal}";
            string tip = $"{item.Name} (x{item.Quantity}) · {price} · {item.UnitWeight} lbs";
            yield return new BarterSpriteCell(item.Key, item.Name, item.Quantity, item.Icon, tip);
        }
    }

    private void ShowItemDetails(BarterItemEntry item, bool isMerchantSide)
    {
        if (_session == null) return;
        long unitVal = isMerchantSide ? _session.UnitBuyValue(item) : _session.UnitSellValue(item);
        string priceTag = isMerchantSide && !item.IsCaps ? $"≈${unitVal}" : $"${unitVal}";
        string desc = string.IsNullOrWhiteSpace(item.Description) ? "" : $"\n{item.Description}";
        _replyMonitor.Text = $"{item.Name} (x{item.Quantity}) · Valor: {priceTag} · Peso: {item.UnitWeight} lbs{desc}";
        if (_replyMonitor.GetVScrollBar() is { } bar) bar.Value = 0;
    }

    private void ScrollReply(int delta)
    {
        if (_replyMonitor.GetVScrollBar() is not { } bar) return;
        bar.Value = Math.Clamp(bar.Value + delta, bar.MinValue, bar.MaxValue);
    }

    private void LoadClassicArt()
    {
        try
        {
            _upperChrome.Texture = ClassicInterfaceAssets.GetAsset("hrp:art/intrface/hr_alltlk").Texture;
        }
        catch (Exception)
        {
            _upperChrome.Texture = null;
        }
        try
        {
            _barterDeck.Texture = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/barter").Texture;
        }
        catch (Exception)
        {
            _barterDeck.Texture = null;
        }
    }

    private static void StyleDollarTotal(Label label)
    {
        ClassicUiFonts.Apply(label, 101);
        label.AddThemeColorOverride("font_color", new Color("f4f4ec"));
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 2);
    }

    private static void MakeHotspot(Button button, string fallbackText)
    {
        button.Text = fallbackText;
        button.Flat = string.IsNullOrEmpty(fallbackText);
        if (button.Flat)
        {
            var empty = new StyleBoxEmpty();
            button.AddThemeStyleboxOverride("normal", empty);
            button.AddThemeStyleboxOverride("focus", empty);
            button.AddThemeStyleboxOverride("disabled", empty);
            button.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(1f, 0.85f, 0.45f, 0.10f) });
            button.AddThemeStyleboxOverride("pressed", new StyleBoxFlat { BgColor = new Color(0.95f, 0.28f, 0.18f, 0.16f) });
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

    private sealed record BarterSpriteCell(string Key, string Name, int Quantity, Texture2D? Icon, string Tooltip);

    private partial class BarterItemSlot : Control
    {
        public Func<Variant>? DragData;
        public Func<Variant, bool>? Accepts;
        public Action<Variant>? Dropped;
        public Action? Selected;
        public Action<bool>? Activated;
        public Action? RightClicked;
        public Texture2D? Icon;
        private readonly Panel _highlight = new() { MouseFilter = MouseFilterEnum.Ignore, Visible = false };

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            FocusMode = FocusModeEnum.None;
            var style = new StyleBoxFlat
            {
                BgColor = new Color(0.95f, 0.82f, 0.35f, 0.14f),
                BorderColor = new Color(0.95f, 0.84f, 0.38f, 0.85f),
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1
            };
            _highlight.AddThemeStyleboxOverride("panel", style);
            AddChild(_highlight);
            _highlight.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        public void SetSelected(bool selected) => _highlight.Visible = selected;

        public override void _GuiInput(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } left)
            {
                Selected?.Invoke();
                if (left.DoubleClick)
                {
                    Activated?.Invoke(left.ShiftPressed);
                    AcceptEvent();
                }
            }
            else if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
            {
                RightClicked?.Invoke();
                AcceptEvent();
            }
        }

        public override Variant _GetDragData(Vector2 position)
        {
            Variant data = DragData?.Invoke() ?? default;
            if (data.VariantType == Variant.Type.Nil) return data;
            if (Icon != null)
            {
                var preview = new TextureRect
                {
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Texture = Icon,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    CustomMinimumSize = new Vector2(84, 56),
                    Size = new Vector2(84, 56),
                    MouseFilter = MouseFilterEnum.Ignore,
                    TextureFilter = TextureFilterEnum.Nearest
                };
                SetDragPreview(preview);
            }
            return data;
        }

        public override bool _CanDropData(Vector2 position, Variant data) => Accepts?.Invoke(data) == true;
        public override void _DropData(Vector2 position, Variant data) { if (Accepts?.Invoke(data) == true) Dropped?.Invoke(data); }
    }

    private partial class BarterSpriteColumn : ScrollContainer
    {
        public Func<string, Variant>? DragData;
        public Func<Variant, bool>? Accepts;
        public Action<Variant>? Dropped;
        public Action<string>? Selected;
        public Action<string, bool>? Activated;
        public Action<string>? RightClicked;

        private VBoxContainer _rows = null!;
        private readonly Dictionary<string, BarterItemSlot> _slots = new(StringComparer.Ordinal);

        public override void _Ready()
        {
            HorizontalScrollMode = ScrollMode.Disabled;
            VerticalScrollMode = ScrollMode.ShowNever;
            AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
            _rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            _rows.AddThemeConstantOverride("separation", 2);
            AddChild(_rows);
        }

        public void Refresh(IEnumerable<BarterSpriteCell> cells, string? selectedKey)
        {
            _slots.Clear();
            foreach (Node child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
            foreach (BarterSpriteCell cell in cells)
            {
                if (cell.Quantity <= 0) continue;
                var slot = new BarterItemSlot
                {
                    Name = "BarterSprite_" + cell.Key,
                    CustomMinimumSize = new Vector2(0, 48),
                    TooltipText = cell.Tooltip,
                    Icon = cell.Icon,
                    DragData = () => DragData?.Invoke(cell.Key) ?? default,
                    Accepts = data => Accepts?.Invoke(data) == true,
                    Dropped = data => Dropped?.Invoke(data),
                    Selected = () => Selected?.Invoke(cell.Key),
                    Activated = shift => Activated?.Invoke(cell.Key, shift),
                    RightClicked = () => RightClicked?.Invoke(cell.Key)
                };
                _rows.AddChild(slot);
                slot.SetSelected(cell.Key == selectedKey);
                _slots[cell.Key] = slot;

                var icon = new TextureRect
                {
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    Texture = cell.Icon,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = MouseFilterEnum.Ignore,
                    TextureFilter = TextureFilterEnum.Nearest
                };
                slot.AddChild(icon);
                icon.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                icon.OffsetLeft = 4;
                icon.OffsetTop = 3;
                icon.OffsetRight = -4;
                icon.OffsetBottom = -3;

                if (cell.Quantity > 1)
                {
                    var qty = new Label
                    {
                        Text = $"x{cell.Quantity}",
                        Position = new Vector2(3, 1),
                        Size = new Vector2(72, 13),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        MouseFilter = MouseFilterEnum.Ignore
                    };
                    ClassicUiFonts.Apply(qty, 101);
                    qty.AddThemeColorOverride("font_color", new Color("f4f4ec"));
                    qty.AddThemeColorOverride("font_outline_color", Colors.Black);
                    qty.AddThemeConstantOverride("outline_size", 2);
                    slot.AddChild(qty);
                }
            }
        }

        public void SetSelectedKey(string? selectedKey)
        {
            foreach (var (k, slot) in _slots) slot.SetSelected(k == selectedKey);
        }

        public override bool _CanDropData(Vector2 position, Variant data) => Accepts?.Invoke(data) == true;
        public override void _DropData(Vector2 position, Variant data) { if (Accepts?.Invoke(data) == true) Dropped?.Invoke(data); }
    }
}
