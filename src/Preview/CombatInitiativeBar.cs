using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Modular Fallout 2 Combat Initiative HUD built from <c>res://Assets/UI/Initiative/</c> (structure caps, 9-slice rail,
/// faction frames, segmented HP bar, AP pips, status icons, turn banner and next-round progress track).
/// <para>
/// Only displays combatants who are actually participating in the fight (<see cref="CombatantState.ParticipatingInCombat"/>
/// or currently taking their turn); passive bystanders (e.g. peaceful Arroyo villagers during a Spore Plant encounter)
/// never appear in the queue. Uses stylized CRT silhouette placeholders in the portrait well (never kit sample portraits).
/// </para>
/// </summary>
public partial class CombatInitiativeBar : Control
{
    private const string KitRoot = "res://Assets/UI/Initiative/";
    private const int MaxVisibleSlots = 8;

    // Native authoring coordinates from Fallout2_Initiative_Modular_Kit (manifest.json / InitiativeBar.tscn).
    private const float PointerOverhang = 24f;
    private const float LeftCapW = 144f;
    private const float RightCapW = 145f;
    private const float RailH = 218f;
    private const float CardW = 150f;
    private const float CardH = 190f;
    private const float CardGap = 6f;
    private const float CardPitch = CardW + CardGap;
    private const float RailPadX = 12f;
    private const float BottomGap = 10f;
    private const float BottomH = 59f;
    private const float NativeTotalH = PointerOverhang + RailH + BottomGap + BottomH; // 311px native

    private readonly ResourceScope _resources = new();
    private readonly Dictionary<string, Texture2D?> _kitTextures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D> _placeholderPortraits = new(StringComparer.Ordinal);
    private readonly List<string> _slotIds = new();

    private readonly Control _canvas = new() { Name = "InitiativeCanvas", MouseFilter = MouseFilterEnum.Ignore };
    private readonly NinePatchRect _railCenter = new() { Name = "RailCenter", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _leftCap = new() { Name = "LeftCap", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _vaultBoy = new() { Name = "VaultBoy", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _roundLabel = new() { Name = "InitiativeRoundLabel", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _rightCap = new() { Name = "RightCap", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _rightLed = new() { Name = "RightTurnLed", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _rightTurnHeader = new() { Name = "RightTurnLabel", Text = "TURNO", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _rightTurnName = new() { Name = "RightTurnName", Text = "VOCÊ", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _cardsHost = new() { Name = "InitiativeSlotsRow", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Button _scrollLeftBtn = new() { Name = "ScrollLeftButton", FocusMode = FocusModeEnum.None, Visible = false };
    private readonly Button _scrollRightBtn = new() { Name = "ScrollRightButton", FocusMode = FocusModeEnum.None, Visible = false };

    private readonly NinePatchRect _turnBanner = new() { Name = "TurnBanner", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _turnBannerHeader = new() { Name = "TurnHeader", Text = "TURNO ATUAL", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _turnBannerName = new() { Name = "CurrentTurnName", Text = "VOCÊ", MouseFilter = MouseFilterEnum.Ignore };
    private readonly NinePatchRect _progressTrack = new() { Name = "ProgressTrack", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _nextRoundClip = new() { Name = "NextRoundClip", ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _nextRoundRow = new() { Name = "InitiativeNextRoundBar", MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _nextRoundChangedBadge = new() { Name = "NextRoundChangedBadge", Visible = false, MouseFilter = MouseFilterEnum.Ignore };

    private TextureRect? _activeFrameRect;
    private TextureRect? _activePointerRect;
    private Color _activePulseColor = new("ffe875");
    private float _topOffset = 10f;
    private float _nativeWidth = 700f;
    private int _pageOffset;
    private CombatSession? _lastCombat;
    private Func<string, string>? _lastResolveName;
    private string? _lastOverrideActiveId;
    private int? _lastOverrideRound;
    private string[]? _lastOverrideOrder;
    private Func<CombatantState, bool>? _lastAutonomousAlly;

    public Action<string>? CombatantClicked;
    public float ActivePulsePhase { get; private set; }
    public bool NextRoundOrderChanged { get; private set; }
    public string[] PredictedNextRoundOrder { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> CurrentOrderIds => _slotIds;
    public int SlotCount => _slotIds.Count;
    public Color ActivePulseBorderColor => _activeFrameRect != null && IsInstanceValid(_activeFrameRect) ? _activePulseColor : Colors.Transparent;

    public override void _Ready()
    {
        Name = "CombatInitiativeBar";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AnchorLeft = 0.5f;
        AnchorRight = 0.5f;
        AnchorTop = 0f;
        AnchorBottom = 0f;

        AddChild(_canvas);

        ConfigureNinePatch(_railCenter, "01_structure/rail_center_9slice.png", 18, 32, 18, 37);
        _canvas.AddChild(_railCenter);

        ConfigureTexRect(_leftCap, "01_structure/bar_left_cap.png");
        _leftCap.Position = new Vector2(0f, PointerOverhang);
        _leftCap.Size = new Vector2(LeftCapW, RailH);
        _canvas.AddChild(_leftCap);

        ConfigureTexRect(_vaultBoy, "07_decoration/vaultboy_green_crt.png");
        _vaultBoy.Position = new Vector2(30f, PointerOverhang + 36f);
        _vaultBoy.Size = new Vector2(84f, 96f);
        _canvas.AddChild(_vaultBoy);

        _roundLabel.Position = new Vector2(20f, PointerOverhang + 136f);
        _roundLabel.Size = new Vector2(104f, 22f);
        _roundLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _roundLabel.AddThemeFontSizeOverride("font_size", 14);
        _roundLabel.AddThemeColorOverride("font_color", new Color("7ce858"));
        _roundLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
        _roundLabel.AddThemeConstantOverride("outline_size", 3);
        _canvas.AddChild(_roundLabel);

        ConfigureTexRect(_rightCap, "01_structure/bar_right_cap.png");
        _rightCap.Size = new Vector2(RightCapW, RailH);
        _canvas.AddChild(_rightCap);

        ConfigureTexRect(_rightLed, "07_decoration/led_green.png");
        _rightLed.Size = new Vector2(22f, 22f);
        _canvas.AddChild(_rightLed);

        _rightTurnHeader.HorizontalAlignment = HorizontalAlignment.Center;
        _rightTurnHeader.AddThemeFontSizeOverride("font_size", 15);
        _rightTurnHeader.AddThemeColorOverride("font_color", new Color("8ce34d"));
        _rightTurnHeader.AddThemeColorOverride("font_outline_color", Colors.Black);
        _rightTurnHeader.AddThemeConstantOverride("outline_size", 3);
        _canvas.AddChild(_rightTurnHeader);

        _rightTurnName.HorizontalAlignment = HorizontalAlignment.Center;
        _rightTurnName.VerticalAlignment = VerticalAlignment.Center;
        _rightTurnName.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _rightTurnName.ClipText = true;
        _rightTurnName.AddThemeFontSizeOverride("font_size", 16);
        _rightTurnName.AddThemeColorOverride("font_color", new Color("96f45e"));
        _rightTurnName.AddThemeColorOverride("font_outline_color", Colors.Black);
        _rightTurnName.AddThemeConstantOverride("outline_size", 3);
        _canvas.AddChild(_rightTurnName);

        _canvas.AddChild(_cardsHost);

        ConfigureScrollButton(_scrollLeftBtn, "06_icons/scroll_left.png", -1);
        ConfigureScrollButton(_scrollRightBtn, "06_icons/scroll_right.png", +1);
        _canvas.AddChild(_scrollLeftBtn);
        _canvas.AddChild(_scrollRightBtn);

        ConfigureNinePatch(_turnBanner, "01_structure/turn_banner_9slice.png", 22, 13, 22, 13);
        _canvas.AddChild(_turnBanner);

        _turnBannerHeader.VerticalAlignment = VerticalAlignment.Center;
        _turnBannerHeader.AddThemeFontSizeOverride("font_size", 14);
        _turnBannerHeader.AddThemeColorOverride("font_color", new Color("ffbf4a"));
        _turnBannerHeader.AddThemeColorOverride("font_outline_color", Colors.Black);
        _turnBannerHeader.AddThemeConstantOverride("outline_size", 2);
        _canvas.AddChild(_turnBannerHeader);

        _turnBannerName.VerticalAlignment = VerticalAlignment.Center;
        _turnBannerName.ClipText = true;
        _turnBannerName.AddThemeFontSizeOverride("font_size", 15);
        _turnBannerName.AddThemeColorOverride("font_color", new Color("94f061"));
        _turnBannerName.AddThemeColorOverride("font_outline_color", Colors.Black);
        _turnBannerName.AddThemeConstantOverride("outline_size", 2);
        _canvas.AddChild(_turnBannerName);

        ConfigureNinePatch(_progressTrack, "01_structure/progress_track_9slice.png", 19, 13, 19, 13);
        _canvas.AddChild(_progressTrack);

        _canvas.AddChild(_nextRoundClip);
        _nextRoundRow.AddThemeConstantOverride("separation", 6);
        _nextRoundRow.Alignment = BoxContainer.AlignmentMode.Begin;
        _nextRoundClip.AddChild(_nextRoundRow);

        _nextRoundChangedBadge.AddThemeConstantOverride("separation", 4);
        _nextRoundChangedBadge.Alignment = BoxContainer.AlignmentMode.End;
        var warnIcon = new TextureRect
        {
            Texture = LoadKitTexture("04_indicators/warning.png"),
            CustomMinimumSize = new Vector2(18f, 18f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };
        var warnLbl = new Label
        {
            Text = "ORDEM MUDA",
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        warnLbl.AddThemeFontSizeOverride("font_size", 12);
        warnLbl.AddThemeColorOverride("font_color", new Color("ffe082"));
        warnLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        warnLbl.AddThemeConstantOverride("outline_size", 2);
        _nextRoundChangedBadge.AddChild(warnIcon);
        _nextRoundChangedBadge.AddChild(warnLbl);
        _canvas.AddChild(_nextRoundChangedBadge);

        GetViewport().SizeChanged += ApplyResponsiveLayout;
    }

    private void ConfigureScrollButton(Button btn, string iconRel, int delta)
    {
        btn.Flat = true;
        btn.MouseDefaultCursorShape = CursorShape.PointingHand;
        btn.Size = new Vector2(38f, 38f);
        var style = _resources.Own(new StyleBoxEmpty());
        btn.AddThemeStyleboxOverride("normal", style);
        btn.AddThemeStyleboxOverride("hover", style);
        btn.AddThemeStyleboxOverride("pressed", style);
        var icon = new TextureRect
        {
            Texture = LoadKitTexture(iconRel),
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };
        icon.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        btn.AddChild(icon);
        btn.Pressed += () =>
        {
            if (_lastCombat == null || _lastResolveName == null) return;
            _pageOffset = Math.Max(0, _pageOffset + delta);
            Refresh(_lastCombat, _lastResolveName, null, _lastOverrideActiveId, _lastOverrideRound, _lastOverrideOrder, _lastAutonomousAlly);
        };
    }

    public void SetTopOffset(float top)
    {
        _topOffset = Math.Max(4f, top);
        ApplyResponsiveLayout();
    }

    public override void _Process(double delta)
    {
        if (!Visible || _activeFrameRect == null || !IsInstanceValid(_activeFrameRect)) return;
        ActivePulsePhase = (ActivePulsePhase + (float)delta * 4.5f) % Mathf.Tau;
        float t = 0.5f + 0.5f * Mathf.Sin(ActivePulsePhase);
        _activePulseColor = new Color("c48526").Lerp(new Color("ffe875"), t);
        _activeFrameRect.Modulate = new Color(1f, 1f, 1f, 0.72f + 0.28f * t);
        if (_activePointerRect != null && IsInstanceValid(_activePointerRect))
            _activePointerRect.Position = new Vector2(51f, -24f - 3.5f * t);
    }

    /// <summary>
    /// Rebuilds the modular initiative bar for active participants in <paramref name="combat"/>.
    /// <paramref name="playerPortrait"/> is intentionally ignored until bespoke remake portraits are produced
    /// (placeholders are used across all cards per user instruction).
    /// </summary>
    public void Refresh(CombatSession? combat, Func<string, string> resolveName, Texture2D? playerPortrait,
        string? overrideActiveId = null, int? overrideRound = null, string[]? overrideOrder = null,
        Func<CombatantState, bool>? autonomousAlly = null)
    {
        ClearChildren(_cardsHost);
        ClearChildren(_nextRoundRow);
        _slotIds.Clear();
        _activeFrameRect = null;
        _activePointerRect = null;
        _lastCombat = combat;
        _lastResolveName = resolveName;
        _lastOverrideActiveId = overrideActiveId;
        _lastOverrideRound = overrideRound;
        _lastOverrideOrder = overrideOrder;
        _lastAutonomousAlly = autonomousAlly;

        if (combat == null || combat.Turn.Over)
        {
            Visible = false;
            NextRoundOrderChanged = false;
            PredictedNextRoundOrder = Array.Empty<string>();
            _pageOffset = 0;
            return;
        }

        string? shownActiveId = overrideActiveId ?? combat.Turn.ActiveId;
        int shownRound = overrideRound ?? combat.Turn.Round;
        string[] sourceOrder = overrideOrder is { Length: > 0 } ? overrideOrder : combat.Turn.Order;

        // Strict active-combatant filter: only show actors actually fighting (never peaceful village bystanders).
        bool IsActiveParticipant(CombatantState c) => c.ParticipatingInCombat || shownActiveId == c.Id || combat.Turn.ActiveId == c.Id;

        string[] livingCurrentOrder = sourceOrder
            .Where(id => combat.Combatants.FirstOrDefault(c => c.Id == id) is { } c && IsActiveParticipant(c))
            .ToArray();
        CombatantState[] nextParticipants = combat.Combatants.Where(IsActiveParticipant).ToArray();
        string[] nextOrder = CombatInitiative.Order(nextParticipants, initiatorId: null);

        if (livingCurrentOrder.Length == 0)
        {
            Visible = false;
            NextRoundOrderChanged = false;
            PredictedNextRoundOrder = Array.Empty<string>();
            return;
        }

        Visible = true;
        PredictedNextRoundOrder = nextOrder;
        NextRoundOrderChanged = !livingCurrentOrder.SequenceEqual(nextOrder, StringComparer.Ordinal);
        _nextRoundChangedBadge.Visible = NextRoundOrderChanged;

        _roundLabel.Text = $"RODADA {shownRound}";

        // Keep active fighter inside visible window if > MaxVisibleSlots.
        int maxOffset = Math.Max(0, livingCurrentOrder.Length - MaxVisibleSlots);
        _pageOffset = Math.Clamp(_pageOffset, 0, maxOffset);
        int activeIdx = Array.IndexOf(livingCurrentOrder, shownActiveId ?? "");
        if (activeIdx >= 0)
        {
            if (activeIdx < _pageOffset) _pageOffset = activeIdx;
            else if (activeIdx >= _pageOffset + MaxVisibleSlots) _pageOffset = activeIdx - MaxVisibleSlots + 1;
        }

        string[] visibleOrder = livingCurrentOrder.Skip(_pageOffset).Take(MaxVisibleSlots).ToArray();
        bool needScroll = livingCurrentOrder.Length > MaxVisibleSlots;
        _scrollLeftBtn.Visible = needScroll && _pageOffset > 0;
        _scrollRightBtn.Visible = needScroll && _pageOffset < maxOffset;

        int slotColumns = Math.Clamp(visibleOrder.Length, 2, MaxVisibleSlots);
        float scrollGutter = needScroll ? 42f : 0f;
        float railW = slotColumns * CardPitch - CardGap + RailPadX * 2f + scrollGutter * 2f;
        // Guarantee comfortable width for bottom turn banner + next-round track.
        railW = Math.Max(railW, 470f);
        float cardsTotalW = visibleOrder.Length * CardPitch - CardGap;
        float cardsStartX = LeftCapW + (railW - cardsTotalW) * 0.5f;

        _railCenter.Position = new Vector2(LeftCapW, PointerOverhang);
        _railCenter.Size = new Vector2(railW, RailH);

        _rightCap.Position = new Vector2(LeftCapW + railW, PointerOverhang);
        _rightLed.Position = new Vector2(LeftCapW + railW + 107f, PointerOverhang + 19f);
        _rightTurnHeader.Position = new Vector2(LeftCapW + railW + 22f, PointerOverhang + 56f);
        _rightTurnHeader.Size = new Vector2(100f, 22f);
        _rightTurnName.Position = new Vector2(LeftCapW + railW + 20f, PointerOverhang + 82f);
        _rightTurnName.Size = new Vector2(104f, 54f);

        _scrollLeftBtn.Position = new Vector2(LeftCapW + 6f, PointerOverhang + (RailH - 38f) * 0.5f);
        _scrollRightBtn.Position = new Vector2(LeftCapW + railW - 44f, PointerOverhang + (RailH - 38f) * 0.5f);

        // Active turn labels on RightCap CRT & Bottom TurnBanner.
        CombatantState? activeActor = shownActiveId != null
            ? combat.Combatants.FirstOrDefault(c => c.Id == shownActiveId)
            : combat.Active;
        bool IsAlly(CombatantState c) => c.PlayerControlled || autonomousAlly?.Invoke(c) == true;
        bool activeIsPlayer = activeActor?.IsPlayer == true;
        bool activeIsAlly = activeActor != null && IsAlly(activeActor);
        string rawActiveName = activeActor == null ? "—"
            : activeIsPlayer ? "VOCÊ"
            : resolveName(activeActor.Id).ToUpperInvariant();
        string rightCrtName = CompactName(rawActiveName, 16);
        string bannerActiveName = activeIsPlayer ? "JOGADOR" : CompactName(rawActiveName, 18);
        Color turnColor = activeIsPlayer ? new Color("96f45e") : activeIsAlly ? new Color("7ce896") : new Color("ff6c5c");
        _rightTurnName.Text = rightCrtName;
        _rightTurnName.AddThemeFontSizeOverride("font_size", rightCrtName.Length <= 6 ? 18 : rightCrtName.Length <= 11 ? 14 : 12);
        _rightTurnName.AddThemeColorOverride("font_color", turnColor);
        _rightTurnHeader.AddThemeColorOverride("font_color", activeIsAlly ? new Color("8ce34d") : new Color("f0866b"));
        _rightLed.Texture = LoadKitTexture(activeIsPlayer ? "07_decoration/led_green.png"
            : activeIsAlly ? "07_decoration/led_amber.png" : "07_decoration/led_red.png");

        // Build all active combatant cards.
        foreach (string id in livingCurrentOrder) _slotIds.Add(id);
        for (int i = 0; i < visibleOrder.Length; i++)
        {
            string id = visibleOrder[i];
            CombatantState c = combat.Get(id);
            bool active = shownActiveId == id;
            Button card = BuildModularCard(c, resolveName(id), active, IsAlly(c), combat.ReservedOverwatchActionPoints(c));
            card.Position = new Vector2(cardsStartX + i * CardPitch, PointerOverhang + 15f);
            _cardsHost.AddChild(card);
        }

        // Bottom TurnBanner + ProgressTrack spanning comfortably below the full bar (no clipping or overlap).
        _nativeWidth = LeftCapW + railW + RightCapW;
        float bottomY = PointerOverhang + RailH + BottomGap;
        const float bottomMargin = 20f;
        const float bottomSplitGap = 8f;
        float bottomTotalW = _nativeWidth - bottomMargin * 2f;
        float bannerW = Math.Clamp(bottomTotalW * 0.40f, 276f, 344f);
        float trackW = Math.Max(260f, bottomTotalW - bannerW - bottomSplitGap);
        float bannerX = bottomMargin;
        float trackX = bannerX + bannerW + bottomSplitGap;

        _turnBanner.Position = new Vector2(bannerX, bottomY);
        _turnBanner.Size = new Vector2(bannerW, BottomH);
        _turnBannerHeader.Position = new Vector2(bannerX + 20f, bottomY + 14f);
        _turnBannerHeader.Size = new Vector2(106f, 30f);
        _turnBannerName.Position = new Vector2(bannerX + 128f, bottomY + 14f);
        _turnBannerName.Size = new Vector2(bannerW - 146f, 30f);
        _turnBannerName.Text = bannerActiveName;
        _turnBannerName.AddThemeFontSizeOverride("font_size", bannerActiveName.Length <= 12 ? 15 : 13);
        _turnBannerName.AddThemeColorOverride("font_color", turnColor);

        _progressTrack.Position = new Vector2(trackX, bottomY);
        _progressTrack.Size = new Vector2(trackW, BottomH);

        float badgeW = NextRoundOrderChanged ? 126f : 0f;
        float clipW = Math.Max(90f, trackW - 32f - (NextRoundOrderChanged ? badgeW + 8f : 0f));
        _nextRoundClip.Position = new Vector2(trackX + 18f, bottomY + 14f);
        _nextRoundClip.Size = new Vector2(clipW, 30f);
        _nextRoundRow.Position = Vector2.Zero;
        _nextRoundRow.Size = new Vector2(clipW, 30f);

        _nextRoundChangedBadge.Position = new Vector2(trackX + trackW - badgeW - 16f, bottomY + 16f);
        _nextRoundChangedBadge.Size = new Vector2(badgeW, 26f);

        for (int i = 0; i < nextOrder.Length; i++)
        {
            string id = nextOrder[i];
            CombatantState c = combat.Get(id);
            bool shifted = i >= livingCurrentOrder.Length || livingCurrentOrder[i] != id;
            if (i > 0)
            {
                var chevron = new TextureRect
                {
                    Texture = LoadKitTexture("06_icons/chevron.png"),
                    CustomMinimumSize = new Vector2(16f, 16f),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    Modulate = shifted ? new Color("f7d97e") : new Color("74aa46"),
                    MouseFilter = MouseFilterEnum.Ignore
                };
                _nextRoundRow.AddChild(chevron);
            }
            var chip = new Label
            {
                Name = $"NextRoundSlot_{SanitizeName(id)}",
                Text = $"{i + 1}.{CompactName(resolveName(id), 12)}",
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            chip.AddThemeFontSizeOverride("font_size", 13);
            chip.AddThemeColorOverride("font_color", shifted ? new Color("ffe082") : IsAlly(c) ? new Color("9ff788") : new Color("d6e3da"));
            chip.AddThemeColorOverride("font_outline_color", Colors.Black);
            chip.AddThemeConstantOverride("outline_size", 2);
            _nextRoundRow.AddChild(chip);
        }

        ApplyResponsiveLayout();
    }

    public Button? SlotButtonFor(string combatantId) =>
        _cardsHost.FindChild($"InitiativeSlot_{SanitizeName(combatantId)}", true, false) as Button;

    private Button BuildModularCard(CombatantState combatant, string displayName, bool active, bool ally, int? reservedAp)
    {
        var button = new Button
        {
            Name = $"InitiativeSlot_{SanitizeName(combatant.Id)}",
            Flat = true,
            Size = new Vector2(CardW, CardH),
            CustomMinimumSize = new Vector2(CardW, CardH),
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = $"Clique para centralizar a câmera em {displayName} · HP {combatant.HitPoints}/{combatant.Stats.MaxHitPoints} · SEQ {combatant.Stats.Sequence}"
        };
        var emptyStyle = _resources.Own(new StyleBoxEmpty());
        button.AddThemeStyleboxOverride("normal", emptyStyle);
        button.AddThemeStyleboxOverride("hover", emptyStyle);
        button.AddThemeStyleboxOverride("pressed", emptyStyle);
        button.AddThemeStyleboxOverride("focus", emptyStyle);

        string clickedId = combatant.Id;
        button.Pressed += () => CombatantClicked?.Invoke(clickedId);

        // 1. Card base plate
        button.AddChild(MakeLayer("Base", "02_cards/card_base.png", Vector2.Zero, new Vector2(CardW, CardH)));

        // 2. Portrait well (dark CRT scanline background + clean placeholder silhouette, NEVER kit sample portraits)
        button.AddChild(MakeLayer("PortraitBg", "02_cards/portrait_background.png", new Vector2(13f, 14f), new Vector2(124f, 118f)));
        var portrait = new TextureRect
        {
            Name = "Portrait",
            Texture = PlaceholderPortraitFor(combatant),
            Position = new Vector2(13f, 14f),
            Size = new Vector2(124f, 118f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        button.AddChild(portrait);

        // Subtle name plate at the bottom inside the portrait aperture so placeholder identity is always legible.
        var namePlate = new ColorRect
        {
            Position = new Vector2(15f, 107f),
            Size = new Vector2(120f, 22f),
            Color = new Color(0.03f, 0.06f, 0.04f, 0.78f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        button.AddChild(namePlate);
        var nameLbl = new Label
        {
            Position = new Vector2(17f, 108f),
            Size = new Vector2(116f, 20f),
            Text = CompactName(displayName, 13),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        nameLbl.AddThemeFontSizeOverride("font_size", 13);
        nameLbl.AddThemeColorOverride("font_color", active ? new Color("fff0a8")
            : ally ? new Color("9ff788") : new Color("f4bcb0"));
        nameLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        nameLbl.AddThemeConstantOverride("outline_size", 2);
        button.AddChild(nameLbl);

        // 3. Faction frame + Active/Hover overlay frames
        string factionKey = ally ? "ally" : combatant.Passive ? "neutral" : "enemy";
        button.AddChild(MakeLayer("FactionFrame", $"03_frames/frame_{factionKey}.png", Vector2.Zero, new Vector2(CardW, CardH)));

        var activeFrame = MakeLayer("ActiveFrame", "03_frames/frame_active.png", Vector2.Zero, new Vector2(CardW, CardH));
        activeFrame.Visible = active;
        button.AddChild(activeFrame);

        var hoverFrame = MakeLayer("HoverFrame", "03_frames/frame_hover.png", Vector2.Zero, new Vector2(CardW, CardH));
        hoverFrame.Visible = false;
        button.AddChild(hoverFrame);

        button.MouseEntered += () => hoverFrame.Visible = true;
        button.MouseExited += () => hoverFrame.Visible = false;

        // 4. Active triangle pointer overhanging card top
        var pointer = MakeLayer("SelectionPointer", "04_indicators/selected_triangle_top.png", new Vector2(51f, -24f), new Vector2(48f, 30f));
        pointer.Visible = active;
        button.AddChild(pointer);
        if (active)
        {
            _activeFrameRect = activeFrame;
            _activePointerRect = pointer;
        }

        // 5. Faction badge icon (top-left of portrait)
        button.AddChild(MakeLayer("FactionIcon", $"06_icons/{factionKey}.png", new Vector2(16f, 16f), new Vector2(26f, 26f)));

        // 6. Primary Status icon (bottom-right above name strip) + compact condition tags for full readability & QA checks
        string? primaryStatusIcon = !combatant.Alive ? "dead"
            : reservedAp.HasValue ? "clock"
            : (combatant.Conditions & (DamageFlags.KnockedDown | DamageFlags.KnockedOut | DamageFlags.Blind)) != 0 ? "stunned"
            : (combatant.Conditions & (DamageFlags.CrippledArms | DamageFlags.CrippledLegs)) != 0 ? "bleeding"
            : combatant.Poison.Active ? "burning"
            : null;
        if (primaryStatusIcon != null)
            button.AddChild(MakeLayer("StatusIcon", $"06_icons/{primaryStatusIcon}.png", new Vector2(107f, 78f), new Vector2(26f, 26f)));

        var badges = new VBoxContainer
        {
            Name = "ConditionBadges",
            Position = new Vector2(88f, 16f),
            Size = new Vector2(46f, 62f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        badges.AddThemeConstantOverride("separation", 1);
        button.AddChild(badges);

        if (reservedAp is int resAp)
        {
            string watch = $"Overwatch · {resAp} AP reservados";
            AddConditionBadge(badges, "VIGIA", watch, new Color("bde67c"));
            button.TooltipText += $" · {watch}";
        }
        if (combatant.Poison.Active) AddConditionBadge(badges, "VEN", "Envenenado", new Color("48e662"));
        if (combatant.Conditions.HasFlag(DamageFlags.Blind)) AddConditionBadge(badges, "CEG", "Olhos danificados / Cego", new Color("f0c44e"));
        if ((combatant.Conditions & (DamageFlags.CrippledArms | DamageFlags.CrippledLegs)) != 0) AddConditionBadge(badges, "ALE", "Membro aleijado", new Color("f08a42"));
        if ((combatant.Conditions & (DamageFlags.KnockedDown | DamageFlags.KnockedOut)) != 0) AddConditionBadge(badges, "CAI", "Caído / Nocauteado", new Color("f25454"));

        // 7. HP numeric readout + segmented HP bar (using kit's hp_bg.png + clipped hp_fill_{green,amber,red}.png)
        int maxHp = Math.Max(1, combatant.Stats.MaxHitPoints);
        int curHp = Math.Clamp(combatant.HitPoints, 0, maxHp);
        float hpRatio = (float)curHp / maxHp;
        string hpFillRel = hpRatio <= 0.25f ? "04_indicators/hp_fill_red.png"
            : hpRatio <= 0.55f ? "04_indicators/hp_fill_amber.png"
            : "04_indicators/hp_fill_green.png";
        Color hpColor = hpRatio <= 0.25f ? new Color("e64533")
            : hpRatio <= 0.55f ? new Color("f0ad33")
            : new Color("80e652");

        var hpHeader = new Label
        {
            Position = new Vector2(18f, 136f),
            Size = new Vector2(28f, 18f),
            Text = "HP",
            MouseFilter = MouseFilterEnum.Ignore
        };
        hpHeader.AddThemeFontSizeOverride("font_size", 13);
        hpHeader.AddThemeColorOverride("font_color", new Color("e0c79c"));
        button.AddChild(hpHeader);

        var hpValue = new Label
        {
            Position = new Vector2(46f, 136f),
            Size = new Vector2(86f, 18f),
            Text = $"{curHp}/{maxHp}",
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore
        };
        hpValue.AddThemeFontSizeOverride("font_size", 13);
        hpValue.AddThemeColorOverride("font_color", hpColor);
        button.AddChild(hpValue);

        const float hpBarW = 112f, hpBarH = 12f;
        button.AddChild(MakeLayer("HPBarBg", "04_indicators/hp_bg.png", new Vector2(19f, 155f), new Vector2(hpBarW, hpBarH)));
        var hpClip = new Control
        {
            Position = new Vector2(19f, 155f),
            Size = new Vector2(MathF.Round(hpBarW * hpRatio), hpBarH),
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        hpClip.AddChild(MakeLayer("HPBarFill", hpFillRel, Vector2.Zero, new Vector2(hpBarW, hpBarH)));
        button.AddChild(hpClip);

        // 8. AP Pips row (ap_ready / ap_queued / ap_spent)
        int maxAp = Math.Clamp(combatant.Stats.MaxActionPoints, 1, 10);
        int visiblePips = Math.Min(maxAp, 8);
        int currentAp = active ? Math.Clamp(combatant.ActionPoints, 0, maxAp) : maxAp;
        int queuedAp = reservedAp ?? 0;
        float pipPitch = visiblePips <= 8 ? 15f : 12f;
        float rowW = visiblePips * pipPitch;
        float startX = (CardW - rowW) * 0.5f;
        for (int p = 0; p < visiblePips; p++)
        {
            string pipTex = p < currentAp
                ? (active && p >= currentAp - queuedAp ? "04_indicators/ap_queued.png" : "04_indicators/ap_ready.png")
                : "04_indicators/ap_spent.png";
            button.AddChild(MakeLayer($"AP{p}", pipTex, new Vector2(startX + p * pipPitch, 170f), new Vector2(14f, 14f)));
        }

        return button;
    }

    private void ApplyResponsiveLayout()
    {
        if (!IsInsideTree()) return;
        Rect2 vp = GetViewport().GetVisibleRect();
        if (vp.Size.X <= 1f || vp.Size.Y <= 1f) return;

        // Scale down gracefully so the modular bar stays crisp, compact and centered at 1280x720 up to 4K.
        float maxW = Math.Max(320f, vp.Size.X - 36f);
        float targetScaleByHeight = Math.Clamp(vp.Size.Y / 1380f, 0.48f, 0.72f);
        float scale = Math.Min(targetScaleByHeight, maxW / Math.Max(1f, _nativeWidth));
        scale = Math.Clamp(scale, 0.36f, 0.74f);

        _canvas.Scale = new Vector2(scale, scale);
        float scaledW = Mathf.Round(_nativeWidth * scale);
        float scaledH = Mathf.Round(NativeTotalH * scale);

        CustomMinimumSize = new Vector2(scaledW, scaledH);
        Size = new Vector2(scaledW, scaledH);
        OffsetLeft = -scaledW * 0.5f;
        OffsetRight = scaledW * 0.5f;
        OffsetTop = _topOffset;
        OffsetBottom = _topOffset + scaledH;
    }

    private TextureRect MakeLayer(string name, string relPath, Vector2 pos, Vector2 size)
    {
        var rect = new TextureRect
        {
            Name = name,
            Texture = LoadKitTexture(relPath),
            Position = pos,
            Size = size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore
        };
        return rect;
    }

    private void ConfigureTexRect(TextureRect rect, string relPath)
    {
        rect.Texture = LoadKitTexture(relPath);
        rect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        rect.StretchMode = TextureRect.StretchModeEnum.Scale;
    }

    private void ConfigureNinePatch(NinePatchRect patch, string relPath, int left, int top, int right, int bottom)
    {
        patch.Texture = LoadKitTexture(relPath);
        patch.PatchMarginLeft = left;
        patch.PatchMarginTop = top;
        patch.PatchMarginRight = right;
        patch.PatchMarginBottom = bottom;
    }

    private Texture2D? LoadKitTexture(string relPath)
    {
        if (_kitTextures.TryGetValue(relPath, out Texture2D? cached)) return cached;
        string full = KitRoot + relPath;
        Texture2D? tex = ResourceLoader.Exists(full) ? GD.Load<Texture2D>(full) : null;
        _kitTextures[relPath] = tex;
        return tex;
    }

    private static void AddConditionBadge(VBoxContainer parent, string code, string hint, Color color)
    {
        var lbl = new Label
        {
            Name = "Condition_" + code,
            Text = code,
            TooltipText = hint,
            HorizontalAlignment = HorizontalAlignment.Right,
            MouseFilter = MouseFilterEnum.Ignore
        };
        lbl.AddThemeFontSizeOverride("font_size", 11);
        lbl.AddThemeColorOverride("font_color", color);
        lbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        lbl.AddThemeConstantOverride("outline_size", 3);
        parent.AddChild(lbl);
    }

    /// <summary>
    /// Stylized transparent phosphor-CRT placeholder portrait silhouettes drawn over <c>portrait_background.png</c>
    /// (zero sample portraits from <c>05_portraits</c>; ready to swap cleanly once custom portraits are produced).
    /// </summary>
    private Texture2D PlaceholderPortraitFor(CombatantState combatant)
    {
        string kind = combatant.IsPlayer ? "player"
            : combatant.Pid == 0x0100017E ? "ant"
            : combatant.Pid == WorldSession.RadscorpionPid ? "scorpion"
            : combatant.Pid == WorldSession.SporePlantPid ? "spore"
            : combatant.Pid is ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid or WorldSession.GoldenGeckoPid or WorldSession.ToughGoldenGeckoPid ? "gecko"
            : combatant.Pid == 0x01000009 ? "dog"
            : combatant.Pid == 0x0100000A ? "brahmin"
            : combatant.PlayerControlled ? "ally"
            : "human";
        if (_placeholderPortraits.TryGetValue(kind, out Texture2D? existing)) return existing;

        const int w = 62, h = 59;
        using var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        img.Fill(new Color(0, 0, 0, 0));

        Color fg = kind switch
        {
            "player" => new Color("6df05c"),
            "ally" or "dog" => new Color("7ce896"),
            "ant" => new Color("eb7858"),
            "scorpion" => new Color("e8b24d"),
            "spore" => new Color("96db56"),
            "gecko" => new Color("f0a04b"),
            "brahmin" => new Color("c9b48a"),
            _ => new Color("e3846b")
        };
        Color dim = new(fg.R * 0.55f, fg.G * 0.55f, fg.B * 0.55f, 0.72f);
        Color glow = new(fg.R, fg.G, fg.B, 0.24f);

        void Box(int x0, int y0, int x1, int y1, Color c)
        {
            for (int y = Math.Max(0, y0); y <= Math.Min(h - 1, y1); y++)
                for (int x = Math.Max(0, x0); x <= Math.Min(w - 1, x1); x++)
                    img.SetPixel(x, y, c);
        }

        // Subtle CRT targeting corner ticks inside the portrait aperture
        Box(4, 4, 11, 4, dim); Box(4, 4, 4, 11, dim);
        Box(w - 12, 4, w - 5, 4, dim); Box(w - 5, 4, w - 5, 11, dim);
        Box(4, h - 13, 11, h - 13, dim); Box(4, h - 19, 4, h - 13, dim);
        Box(w - 12, h - 13, w - 5, h - 13, dim); Box(w - 5, h - 19, w - 5, h - 13, dim);

        // Soft phosphor halo behind silhouette
        Box(16, 10, 45, 42, glow);

        switch (kind)
        {
            case "ant":
                Box(14, 21, 24, 30, fg); Box(25, 23, 35, 33, fg); Box(36, 20, 49, 34, fg);
                Box(10, 16, 15, 20, dim); Box(18, 31, 20, 41, dim); Box(29, 34, 31, 42, dim); Box(40, 35, 42, 42, dim);
                break;
            case "scorpion":
                Box(18, 25, 38, 35, fg); Box(10, 21, 17, 27, fg);
                Box(38, 17, 46, 26, fg); Box(32, 10, 42, 16, fg); Box(26, 11, 32, 16, new Color("ffe875"));
                Box(20, 36, 22, 42, dim); Box(27, 36, 29, 42, dim); Box(34, 36, 36, 42, dim);
                break;
            case "spore":
                Box(28, 26, 33, 44, dim); // stalk
                Box(18, 34, 27, 39, dim); Box(34, 34, 43, 39, dim); // leaves
                Box(19, 10, 42, 26, fg); // wide flower maw
                Box(24, 15, 37, 21, new Color("2e1612")); // inner mouth
                Box(26, 17, 35, 19, new Color("f0654a"));
                break;
            case "gecko":
                Box(21, 10, 37, 19, fg); // snout & head
                Box(33, 12, 36, 14, new Color("fff088")); // bright gecko eye
                Box(24, 20, 38, 36, fg); // bipedal torso
                Box(15, 23, 23, 27, dim); Box(39, 23, 46, 27, dim); // clawed arms
                Box(23, 37, 28, 45, fg); Box(33, 37, 38, 45, fg); // hind legs
                Box(38, 33, 50, 37, dim); Box(47, 29, 52, 34, dim); // curved tail
                break;
            case "dog":
                Box(18, 16, 28, 25, fg); Box(12, 20, 18, 25, fg); // head & snout
                Box(24, 11, 27, 16, dim); // ear
                Box(24, 24, 43, 34, fg); // body
                Box(43, 20, 48, 26, dim); // tail
                Box(24, 35, 27, 44, dim); Box(39, 35, 42, 44, dim); // legs
                break;
            case "brahmin":
                Box(11, 17, 19, 25, fg); Box(20, 15, 28, 24, fg); // twin heads
                Box(23, 22, 47, 36, fg); // massive torso
                Box(25, 37, 28, 44, dim); Box(42, 37, 45, 44, dim);
                break;
            default: // player / ally / human
                Box(24, 9, 37, 21, fg); // head
                Box(22, 22, 39, 25, dim); // shoulders
                Box(17, 25, 44, 44, fg); // bust/chest
                if (kind == "player")
                    Box(27, 29, 34, 36, new Color("ffe875")); // Vault 13 emblem hint
                break;
        }

        Texture2D tex = _resources.Own(ImageTexture.CreateFromImage(img));
        _placeholderPortraits[kind] = tex;
        return tex;
    }

    private static string CompactName(string name, int maxLen = 14) =>
        string.IsNullOrEmpty(name) ? "—" : name.Length <= maxLen ? name : name[..(maxLen - 1)] + "…";
    private static string SanitizeName(string raw) => raw.Replace(':', '_').Replace('/', '_').Replace(' ', '_');
    private static void ClearChildren(Node parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    public override void _ExitTree()
    {
        if (GetViewport() != null) GetViewport().SizeChanged -= ApplyResponsiveLayout;
        _resources.Dispose();
    }
}
