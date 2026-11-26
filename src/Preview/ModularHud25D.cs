using System;
using System.Collections.Generic;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Approved 2D modules only. Commands and displayed state belong to the live session adapter.</summary>
public partial class ModularHud25D : Control
{
    [Export] public ModularHudLayout? Calibration { get; set; }
    private readonly Control _art = new() { Name = "HudModules", MouseFilter = MouseFilterEnum.Stop };
    private readonly ResourceScope _resources = new();
    private readonly Dictionary<Control, Vector2> _right = new();
    private readonly TextureRect[] _leds = new TextureRect[10];
    private readonly Texture2D[,] _ledTextures = new Texture2D[10, 2];
    private readonly Queue<string> _history = new();
    private readonly Queue<string> _detailedHistory = new();
    private readonly Dictionary<string, string> _lastMessages = new();
    private TextureRect _left = null!, _middle = null!, _rightChassis = null!, _beltLeft = null!, _beltRight = null!;
    private AtlasTexture _leftBeltAtlas = null!, _rightBeltAtlas = null!;
    private HudDigitCounter _hp = null!, _ac = null!;
    private Label _attack = null!, _ap = null!, _hand = null!;
    private MechanicalHudButton _pipButton = null!;
    private TextureRect _equippedItem = null!;
    private HudAimedReticle _aimedReticle = null!;
    private RichTextLabel _log = null!;
    private Button _logExpandToggle = null!;
    private readonly Button _overwatch = new()
    {
        Name = "HudOverwatch", Text = "Overwatch", Visible = false, Disabled = true,
        FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand
    };
    private readonly Button _undoMove = new()
    {
        Name = "HudUndoMove", Text = "Desfazer", Visible = false, Disabled = true,
        FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand
    };
    private bool _overwatchAvailable, _undoMoveAvailable;
    private PanelContainer _expandedLogPanel = null!;
    private RichTextLabel _expandedLog = null!;
    private Control _crt = null!;
    private HudCalibrationOverlay _bounds = null!;
    private int _currentAp = -1;
    public MechanicalHudHatch Hatch { get; } = new();
    public Action? InventoryRequested, MenuRequested, MapRequested, CharacterRequested, PipRequested,
        SwapHandRequested, SkilldexRequested, AttackModeRequested, CycleAttackModeRequested, EndTurnRequested, EndCombatRequested,
        OverwatchRequested, UndoMoveRequested;
    public event Action? LayoutChanged;
    public bool HatchOpen => Hatch.IsOpen;
    public float UserScale { get; private set; } = 1;
    public bool Expanded { get; private set; }
    public bool DebugBounds { get; private set; }
    public bool LogExpanded { get; private set; }
    public string LogText => _log.Text;
    public string ExpandedLogText => _expandedLog.Text;
    public int LitActionPoints => Math.Clamp(_currentAp, 0, 10);
    public float PanelHeight => Calibration == null ? 0 : Calibration.ReferenceSize.Y * _art.Scale.Y - Math.Min(0, Calibration.ScreenOffset.Y);
    public Rect2 ScreenRect => _art.GetGlobalRect();
    public bool ContainsScreenPoint(Vector2 point) => ScreenRect.HasPoint(point)
        || (_overwatch.IsVisibleInTree() && _overwatch.GetGlobalRect().HasPoint(point))
        || (_undoMove.IsVisibleInTree() && _undoMove.GetGlobalRect().HasPoint(point))
        || (_expandedLogPanel != null && _expandedLogPanel.Visible && _expandedLogPanel.GetGlobalRect().HasPoint(point));
    private static Texture2D Tex(string path) => GD.Load<Texture2D>("res://ui/hud25d/selected/" + path);
    private void Right(Control control) => _right[control] = control.Position;
    private Texture2D ChassisRegion(Rect2 region) => _resources.Own(new AtlasTexture
    {
        Atlas = Tex("chassis_estatic_manually_fixed_USE_THIS.png"), Region = region, FilterClip = true
    });
    private TextureRect Sprite(string name, Texture2D texture, Rect2 rect, bool shift = true)
    {
        var sprite = new TextureRect { Name = name, Texture = texture, Position = rect.Position, Size = rect.Size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
        _art.AddChild(sprite); if (shift) Right(sprite); return sprite;
    }
    private Label Text(string name, Rect2 rect, int size)
    {
        var label = new Label { Name = name, Position = rect.Position, Size = rect.Size, MouseFilter = MouseFilterEnum.Ignore,
            ClipText = true, HorizontalAlignment = HorizontalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", new Color("dbc588"));
        _art.AddChild(label); Right(label); return label;
    }
    private MechanicalHudButton Button(string name, Rect2 rect, Texture2D texture, string hint, Action action)
    {
        var button = new MechanicalHudButton { Name = name, Position = rect.Position, Size = rect.Size, TextureNormal = texture,
            IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered, TooltipText = hint,
            MouseDefaultCursorShape = CursorShape.PointingHand, FocusMode = FocusModeEnum.None };
        button.Pressed += () => action(); _art.AddChild(button); Right(button); return button;
    }
    private HudDigitCounter Counter(string name, Rect2 rect)
    {
        var counter = new HudDigitCounter { Name = name, Position = rect.Position, Size = rect.Size };
        _art.AddChild(counter); counter.SetGap(Calibration!.DigitGap); Right(counter); return counter;
    }
    public override void _Ready()
    {
        Name = "ModularHud25D"; MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Calibration ??= GD.Load<ModularHudLayout>("res://ui/hud25d/layout.tres");
        var c = Calibration ?? throw new InvalidOperationException("HUD calibration is missing.");
        UserScale = c.DefaultUserScale; Expanded = c.DefaultExpanded;
        AddChild(_art); _art.Size = c.ReferenceSize;
        _leftBeltAtlas = _resources.Own(new AtlasTexture { Atlas = Tex("belt/left_USE_THIS.png"), Region = new Rect2(0, 0, 300, 211), FilterClip = true });
        _rightBeltAtlas = _resources.Own(new AtlasTexture { Atlas = Tex("belt/right_USE_THIS.png"), Region = new Rect2(113, 0, 459, 226), FilterClip = true });
        _beltLeft = Sprite("BeltLeft", _leftBeltAtlas, c.BeltLeft, false);
        _beltRight = Sprite("BeltRight", _rightBeltAtlas, c.BeltRight, false);
        var source = c.ChassisSourceRegion;
        float rightX = c.ChassisLeftWidth + c.ChassisStretchWidth;
        _left = Sprite("ChassisLeft", ChassisRegion(new(source.Position, new(c.ChassisLeftWidth, source.Size.Y))), new(0, 0, c.ChassisLeftWidth, source.Size.Y), false);
        _middle = Sprite("ChassisLogExtension", ChassisRegion(new(source.Position + new Vector2(c.ChassisLeftWidth, 0), new(c.ChassisStretchWidth, source.Size.Y))), new(c.ChassisLeftWidth, 0, c.ChassisStretchWidth, source.Size.Y), false);
        _rightChassis = Sprite("ChassisRight", ChassisRegion(new(source.Position + new Vector2(rightX, 0), new(source.Size.X - rightX, source.Size.Y))), new(rightX, 0, source.Size.X - rightX, source.Size.Y), false);
        _log = new RichTextLabel { Name = "HudEventLog", Position = c.LogText.Position, Size = c.LogText.Size,
            ScrollFollowing = true, BbcodeEnabled = false, SelectionEnabled = true, MouseFilter = MouseFilterEnum.Stop };
        _log.AddThemeFontSizeOverride("normal_font_size", c.LogFontSize);
        _log.AddThemeColorOverride("default_color", new Color("66ee55")); _art.AddChild(_log);
        _logExpandToggle = new Button { Name = "HudLogExpandToggle", Text = "[+] LOG", Size = new(140, 42),
            FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = "Expandir log detalhado de combate (rolagens, dano bruto/final, DT/DR, críticos)" };
        _logExpandToggle.AddThemeFontSizeOverride("font_size", 22);
        _logExpandToggle.AddThemeColorOverride("font_color", new Color("8cf778"));
        _logExpandToggle.AddThemeColorOverride("font_hover_color", Colors.White);
        var toggleNormal = _resources.Own(new StyleBoxFlat
        {
            BgColor = new Color("0b190df0"), BorderColor = new Color("357830"),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3,
            ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 1, ContentMarginBottom = 1
        });
        var toggleHover = _resources.Own((StyleBoxFlat)toggleNormal.Duplicate());
        toggleHover.BgColor = new Color("163519fa"); toggleHover.BorderColor = new Color("66ee55");
        _logExpandToggle.AddThemeStyleboxOverride("normal", toggleNormal);
        _logExpandToggle.AddThemeStyleboxOverride("hover", toggleHover);
        foreach (Button button in new[] { _overwatch, _undoMove })
        {
            button.AddThemeStyleboxOverride("normal", toggleNormal);
            button.AddThemeStyleboxOverride("hover", toggleHover);
            button.AddThemeColorOverride("font_color", new Color("b5ed96"));
            button.AddThemeFontSizeOverride("font_size", 14);
            button.CustomMinimumSize = new(114, 28);
        }
        _overwatch.Pressed += () => { if (!_overwatch.Disabled) OverwatchRequested?.Invoke(); };
        _undoMove.Pressed += () => { if (!_undoMove.Disabled) UndoMoveRequested?.Invoke(); };
        _logExpandToggle.AddThemeStyleboxOverride("pressed", toggleHover);
        _logExpandToggle.Pressed += () => SetLogExpanded(!LogExpanded);
        _art.AddChild(_logExpandToggle);
        var crt = new ColorRect { Name = "CrtScanlines", Position = c.LogText.Position, Size = c.LogText.Size,
            Color = Colors.Transparent, MouseFilter = MouseFilterEnum.Ignore, Visible = c.CrtEffect };
        var shader = _resources.Own(new Shader { Code = "shader_type canvas_item; void fragment(){float line=step(0.65,fract(FRAGCOORD.y/3.0)); COLOR=vec4(0.0,0.02,0.0,line*0.07);}" });
        crt.Material = _resources.Own(new ShaderMaterial { Shader = shader }); _crt = crt; _art.AddChild(crt);
        Button("HudInventory", c.InventoryButton, Tex("buttons/inv_normal_USE_THIS.png"), "Inventário · I / B", () => InventoryRequested?.Invoke());
        Button("HudMenu", c.MenuButton, Tex("buttons/vent_normal_USE_THIS.png"), "Menu principal · salvar, carregar e opções", () => MenuRequested?.Invoke());
        Button("HudAttackMode", c.WeaponModeButton, Tex("buttons/botão_vermelho_USE_THIS.png"), "Trocar mão ativa · X", () => AttackModeRequested?.Invoke());
        Button("HudMap", c.MapButton, Tex("buttons/map_normal_USE_THIS.png"), "Mapa local", () => MapRequested?.Invoke());
        Button("HudCharacter", c.CharacterButton, Tex("buttons/cha_normal_USE_THIS.png"), "Ficha do personagem · H", () => CharacterRequested?.Invoke());
        _pipButton = Button("HudPip", c.PipButton, Tex("buttons/pip_normal_USE_THIS.png"), "Pip-Boy · diário da sessão", () => PipRequested?.Invoke());
        var attackPanel = Button("HudSwapHand", c.AttackPanel, Tex("attack/plate_USE_THIS.png"), "Clique esquerdo: atacar ou usar item · clique direito: trocar modo (inclui VATS/mirado)", () => SwapHandRequested?.Invoke());
        attackPanel.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
            {
                CycleAttackModeRequested?.Invoke();
                attackPanel.AcceptEvent();
            }
        };
        _equippedItem = Sprite("HudEquippedItem", null!, new(c.AttackPanel.Position + new Vector2(25, 38), new Vector2(620, 145)));
        _equippedItem.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered; _equippedItem.TextureFilter = TextureFilterEnum.Nearest;
        _aimedReticle = new HudAimedReticle { Name = "HudAimedReticle", Position = new(c.AttackPanel.End.X - 66, c.AttackCost.Position.Y - 48), Size = new(44, 44), Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _art.AddChild(_aimedReticle); Right(_aimedReticle);
        _attack = Text("HudAttackName", c.AttackName, 36); _attack.HorizontalAlignment = HorizontalAlignment.Right;
        _hand = Text("HudActiveHand", new(c.AttackPanel.End.X - 240, c.AttackCost.Position.Y, 220, 44), 30);
        _ap = Text("HudActionPoints", new(c.AttackCost.Position, new Vector2(200, 44)), 34); _ap.HorizontalAlignment = HorizontalAlignment.Left;
        for (int i = 0; i < 10; i++)
        {
            _ledTextures[i, 0] = Tex($"leds/ap_{i:00}_off_USE_THIS.png");
            _ledTextures[i, 1] = Tex($"leds/ap_{i:00}_on_USE_THIS.png");
            _leds[i] = Sprite($"ActionPoint{i + 1}", _ledTextures[i, 0], new(c.ApOrigin + new Vector2(c.ApSpacing * i, 0), c.ApSize));
        }
        _hp = Counter("HudHitPoints", c.HitPoints); _ac = Counter("HudArmorClass", c.ArmorClass);
        Hatch.Position = c.Hatch.Position;
        Hatch.Scale = Vector2.One * Math.Min(c.Hatch.Size.X / Hatch.RefSize.X, c.Hatch.Size.Y / Hatch.RefSize.Y);
        _art.AddChild(Hatch); Right(Hatch);
        Hatch.EndTurnRequested = () => EndTurnRequested?.Invoke(); Hatch.EndCombatRequested = () => EndCombatRequested?.Invoke();
        Hatch.StateChanged += RefreshCombatButtons;
        AddChild(_overwatch);
        AddChild(_undoMove);
        // CE interface.cc e97087b: gSkilldexButton at (523,6), red FIDs 6/7, KEY_LOWERCASE_S.
        Button("HudSkilldexRed", c.RightRedButton, Tex("buttons/botão_vermelho_USE_THIS.png"), "Skilldex · usar perícias [F]", () => SkilldexRequested?.Invoke());
        Button("HudSkilldex", c.SkilldexButton, ChassisRegion(new(c.SkilldexButton.Position + source.Position, c.SkilldexButton.Size)), "Skilldex · usar perícias [F]", () => SkilldexRequested?.Invoke());
        _bounds = new HudCalibrationOverlay { Name = "CalibrationBounds", Target = _art, MouseFilter = MouseFilterEnum.Ignore }; _art.AddChild(_bounds);

        _expandedLogPanel = new PanelContainer { Name = "HudExpandedLogPanel", Visible = false, MouseFilter = MouseFilterEnum.Stop };
        _expandedLogPanel.AddThemeStyleboxOverride("panel", _resources.Own(new StyleBoxFlat
        {
            BgColor = new Color("071108f2"), BorderColor = new Color("357830"),
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8
        }));
        var expandedBox = new VBoxContainer(); expandedBox.AddThemeConstantOverride("separation", 6); _expandedLogPanel.AddChild(expandedBox);
        var expandedHeader = new HBoxContainer(); expandedBox.AddChild(expandedHeader);
        var expandedTitle = new Label { Text = "LOG DETALHADO DE COMBATE · ROLAGENS, CRÍTICOS & DT/DR", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        expandedTitle.AddThemeFontSizeOverride("font_size", 12);
        expandedTitle.AddThemeColorOverride("font_color", new Color("d8b46a"));
        expandedHeader.AddChild(expandedTitle);
        var expandedClose = new Button { Text = "Fechar", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
        expandedClose.AddThemeFontSizeOverride("font_size", 11);
        expandedClose.Pressed += () => SetLogExpanded(false);
        expandedHeader.AddChild(expandedClose);
        _expandedLog = new RichTextLabel { Name = "HudExpandedLogText", SizeFlagsVertical = SizeFlags.ExpandFill,
            ScrollFollowing = true, BbcodeEnabled = false, SelectionEnabled = true, MouseFilter = MouseFilterEnum.Stop };
        _expandedLog.AddThemeFontSizeOverride("normal_font_size", 13);
        _expandedLog.AddThemeColorOverride("default_color", new Color("84f570"));
        expandedBox.AddChild(_expandedLog);
        AddChild(_expandedLogPanel);

        GetViewport().SizeChanged += Layout;
        Layout();
    }
    public void SetPipBoyAvailable(bool available)
    {
        if (_pipButton == null) return;
        _pipButton.Modulate = available ? Colors.White : new Color(.55f, .55f, .55f);
        _pipButton.TooltipText = available
            ? "Pip-Boy · diário da sessão"
            : "Pip-Boy indisponível no Templo dos Ensaios · concluindo a prova de Cameron ao chegar em Arroyo ele é desbloqueado";
    }
    public void SetLogExpanded(bool expanded)
    {
        LogExpanded = expanded;
        if (_expandedLogPanel != null) _expandedLogPanel.Visible = expanded;
        if (_logExpandToggle != null) _logExpandToggle.Text = expanded ? "[-] LOG" : "[+] LOG";
        Layout();
    }
    public void SetPresentation(float userScale, bool expanded, bool debugBounds = false)
    {
        UserScale = Math.Clamp(userScale, .5f, 1.8f); Expanded = expanded; DebugBounds = debugBounds;
        if (IsNodeReady()) Layout();
    }
    private void Layout()
    {
        if (Calibration == null || _bounds == null) return;
        var c = Calibration; Vector2 screen = GetViewportRect().Size;
        float scale = Math.Min(screen.Y * c.ScreenHeightFraction / c.ReferenceSize.Y * UserScale,
            Math.Max(1, screen.X - 16) / c.ReferenceSize.X);
        float remaining = Math.Max(0, (screen.X - 16) / scale - c.ReferenceSize.X);
        float extra = Expanded ? Math.Min(c.ExpandedLogWidth, remaining * .6f) : 0;
        float width = c.ReferenceSize.X + extra;
        float leftStrap = Expanded ? Math.Min(300, (remaining - extra) * .35f) : 0;
        float rightStrap = Expanded ? Math.Min(459, remaining - extra - leftStrap) : 0;
        foreach (var entry in _right)
        {
            if (entry.Key is MechanicalHudButton button) button.ReleaseFeedback();
            entry.Key.Position = entry.Value + new Vector2(extra, 0);
        }
        _middle.Size = new(c.ChassisStretchWidth + extra, c.ReferenceSize.Y);
        _rightChassis.Position = new(c.ChassisLeftWidth + c.ChassisStretchWidth + extra, 0);
        _log.Size = c.LogText.Size + new Vector2(extra, 0); _crt.Size = _log.Size;
        if (_logExpandToggle != null)
        {
            float toggleW = Math.Clamp(_log.Size.X * 0.24f, 120, 164);
            _logExpandToggle.Size = new(toggleW, 40);
            _logExpandToggle.Position = new(_log.Position.X + _log.Size.X - toggleW - 6, _log.Position.Y + 4);
        }
        _beltLeft.Visible = Expanded && leftStrap > 1; _beltRight.Visible = Expanded && rightStrap > 1;
        // Crop the straps at narrow aspect ratios; keep both the approved pixels and all control sizes unchanged.
        _leftBeltAtlas.Region = new(300 - Math.Max(1, leftStrap), 0, Math.Max(1, leftStrap), 211);
        _rightBeltAtlas.Region = new(113, 0, Math.Max(1, rightStrap), 226);
        _beltLeft.Position = new(-leftStrap + 3, c.BeltLeft.Position.Y); _beltLeft.Size = new(Math.Max(1, leftStrap), 211);
        _beltRight.Position = new(width - 3, c.BeltRight.Position.Y); _beltRight.Size = new(Math.Max(1, rightStrap), 226);
        _art.Size = new(width, c.ReferenceSize.Y); _art.Scale = Vector2.One * scale;
        _art.Position = new((screen.X - (width + rightStrap - leftStrap) * scale) / 2 + c.ScreenOffset.X,
            screen.Y - c.ReferenceSize.Y * scale + c.ScreenOffset.Y);
        Vector2 watchSize = _overwatch.GetCombinedMinimumSize();
        float watchX = _art.Position.X + (Hatch.Position.X + Hatch.RefSize.X * Hatch.Scale.X / 2) * scale - watchSize.X / 2;
        _overwatch.Position = new(Math.Clamp(watchX, 8, Math.Max(8, screen.X - watchSize.X - 8)),
            Math.Max(8, _art.Position.Y - watchSize.Y - 3));
        Vector2 undoSize = _undoMove.GetCombinedMinimumSize();
        float undoX = _overwatch.Position.X - undoSize.X - 6;
        Vector2 undoPosition = undoX >= 8 ? new(undoX, _overwatch.Position.Y)
            : new(_overwatch.Position.X, Math.Max(8, _overwatch.Position.Y - undoSize.Y - 6));
        if (_expandedLogPanel != null)
        {
            float panelW = Math.Clamp(_log.Size.X * scale + 200, 360, Math.Max(360, screen.X - 24));
            float panelH = Math.Clamp(230, 140, Math.Max(140, _art.Position.Y - 16));
            float panelX = Math.Clamp(_art.Position.X + _log.Position.X * scale - 20, 12, Math.Max(12, screen.X - panelW - 12));
            float panelY = Math.Max(8, _art.Position.Y - panelH - 6);
            _expandedLogPanel.Position = new(panelX, panelY);
            _expandedLogPanel.Size = new(panelW, panelH);
            if (LogExpanded && _expandedLogPanel.GetRect().Intersects(new Rect2(undoPosition, undoSize)))
                undoPosition.Y = Math.Max(8, _expandedLogPanel.Position.Y - undoSize.Y - 6);
        }
        _undoMove.Position = undoPosition;
        _bounds.Size = _art.Size; _bounds.Visible = DebugBounds; _bounds.QueueRedraw();
        LayoutChanged?.Invoke();
    }
    public void SetSession(int hp, int ac, int ap, int maxAp, string attack, int cost, string hand, bool combat, bool playerTurn, bool aimed = false)
    {
        _hp.SetValue(hp); _ac.SetValue(ac);
        _attack.Text = aimed ? $"{attack} · MIRA" : attack;
        _hand.Text = hand.Contains("ESQUERDA") ? "ESQ · X" : "DIR · X"; _ap.Text = $"AP {cost}";
        _aimedReticle.Visible = aimed;
        int available = Math.Clamp(ap, 0, Math.Max(0, maxAp));
        if (_currentAp != available)
        {
            _currentAp = available;
            for (int i = 0; i < 10; i++) _leds[i].Texture = _ledTextures[i, i < available ? 1 : 0];
        }
        Hatch.SetCombat(combat, playerTurn);
    }
    public void SetOverwatch(bool available, string hint)
    {
        _overwatchAvailable = available;
        _overwatch.TooltipText = hint;
        RefreshCombatButtons();
    }
    public void SetUndoMove(bool available)
    {
        _undoMoveAvailable = available;
        _undoMove.TooltipText = available ? "Desfazer o último movimento · Back no controle" : "Desfazer indisponível agora.";
        RefreshCombatButtons();
    }
    private void RefreshCombatButtons()
    {
        _overwatch.Visible = Hatch.IsOpen && Hatch.AnimationComplete;
        _overwatch.Disabled = !_overwatch.Visible || !_overwatchAvailable;
        _undoMove.Visible = _overwatch.Visible;
        _undoMove.Disabled = !_undoMove.Visible || !_undoMoveAvailable;
    }
    public void SetEquippedItem(Texture2D? texture, string mode)
    { _equippedItem.Texture = texture; if (texture != null) _attack.Text = mode; }
    public void AppendLog(string channel, string message, bool repeat = false)
    {
        if (string.IsNullOrWhiteSpace(message) || (!repeat && _lastMessages.TryGetValue(channel, out string? last) && last == message)) return;
        _lastMessages[channel] = message; _history.Enqueue(message); while (_history.Count > 80) _history.Dequeue();
        _log.Text = string.Join("\n", _history);
    }
    public void AppendDetailedLog(string detailedMessage)
    {
        if (string.IsNullOrWhiteSpace(detailedMessage)) return;
        _detailedHistory.Enqueue(detailedMessage);
        while (_detailedHistory.Count > 120) _detailedHistory.Dequeue();
        if (_expandedLog != null) _expandedLog.Text = string.Join("\n", _detailedHistory);
    }
    public void ClearDetailedLog()
    {
        _detailedHistory.Clear();
        if (_expandedLog != null) _expandedLog.Text = "";
    }
    public override void _ExitTree() { GetViewport().SizeChanged -= Layout; _resources.Dispose(); }
}

public partial class HudCalibrationOverlay : Control
{
    public Control? Target { get; set; }
    public override void _Draw()
    {
        if (Target == null) return;
        foreach (Node node in Target.GetChildren())
        {
            if (node is not Control control || node == this || !control.Visible || node.Name.ToString().StartsWith("Belt")) continue;
            DrawRect(new Rect2(control.Position, control.Size * control.Scale), control is BaseButton ? new Color("ffb454") : new Color("5bcddd"), false, 2);
        }
    }
}

public partial class HudAimedReticle : Control
{
    public override void _Draw()
    {
        Vector2 c = Size * 0.5f;
        var ring = new Color("d93426");
        var glow = new Color("f7d466");
        DrawArc(c, 13f, 0, Mathf.Tau, 28, ring, 3.0f, true);
        DrawArc(c, 6.5f, 0, Mathf.Tau, 20, glow, 1.8f, true);
        foreach (Vector2 dir in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
            DrawLine(c + dir * 7.5f, c + dir * 18.5f, ring, 2.6f, true);
        DrawCircle(c, 2.2f, glow);
    }
}
