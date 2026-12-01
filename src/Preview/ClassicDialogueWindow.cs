using System;
using System.Collections.Generic;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Dialogue window for scripted NPCs without Talking Heads (e.g. Klamath NPCs) and steal transfer lists.
/// When <see cref="ConfigureClassicStage"/> is called, renders inside the authentic Fallout 2 640x480
/// <c>hr_alltlk.png</c> + <c>di_talk.frm</c> console with a live 3D <see cref="DialogueWorldCutoutView"/>
/// inside the CRT aperture. Otherwise retains a clean compact layout for Steal lists.
/// </summary>
public partial class ClassicDialogueWindow : AcceptDialog
{
    private const float BaseWidth = 640f;
    private const float BaseHeight = 480f;

    // Compact fallback layout (used for Steal/Plant list)
    private readonly VBoxContainer _compactLayout = new() { Name = "DialogueLayout", CustomMinimumSize = new(560, 220) };
    private readonly Label _speaker = new() { Name = "DialogueSpeaker" };
    private readonly RichTextLabel _reply = new() { Name = "DialogueReply", BbcodeEnabled = false, FitContent = true, ScrollActive = false };
    private readonly VBoxContainer _options = new() { Name = "DialogueOptions" };
    private readonly Button _barter = new() { Name = "DialogueBarter", Text = "BARTER", Visible = false, FocusMode = Control.FocusModeEnum.None };

    // Classic Fallout 2 640x480 stage (used for NPC dialogues without Talking Heads)
    private bool _classicMode;
    private Control? _host;
    private Control? _stage;
    private DialogueWorldCutoutView? _worldCutout;
    private TextureRect? _upperChrome;
    private TextureRect? _lowerChrome;
    private RichTextLabel? _classicReplies;
    private ScrollContainer? _classicOptionScroll;
    private VBoxContainer? _classicOptionList;
    private Label? _classicBarterStatus;
    private TextureButton? _classicBarterDot;
    private Button? _classicBarterButton;
    private readonly List<ImageTexture> _ownedTextures = new();

    public event Action<int>? OptionChosen;
    public Action? BarterRequested { get; set; }
    /// <summary>CE partyMemberControlWindow: Combat Control for a party member speaker.</summary>
    public Action? CombatControlRequested { get; set; }
    private readonly Button _combatControl = new() { Name = "DialogueCombatControl", Text = "CONTROLE DE COMBATE", Visible = false, FocusMode = Control.FocusModeEnum.None };
    private Button? _classicCombatControlButton;
    public bool HasWorldCutout => _classicMode && _worldCutout is { HasWorld: true, Visible: true };
    public IReadOnlyList<string> Options => _optionTexts;
    public string ReplyText => _classicMode && _classicReplies != null ? _classicReplies.Text : _reply.Text;
    private readonly List<string> _optionTexts = new();

    public ClassicDialogueWindow()
    {
        Name = "ClassicDialogueWindow";
        Exclusive = true;
        Transient = true;
        Unresizable = true;

        _compactLayout.AddThemeConstantOverride("separation", 10);
        _speaker.AddThemeFontSizeOverride("font_size", 16);
        _speaker.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        _reply.CustomMinimumSize = new(540, 72);
        _reply.AddThemeColorOverride("default_color", ClassicUiFonts.Green);
        _compactLayout.AddChild(_speaker);
        _compactLayout.AddChild(_reply);
        _compactLayout.AddChild(new HSeparator());
        _compactLayout.AddChild(_options);
        _barter.Pressed += () => BarterRequested?.Invoke();
        _compactLayout.AddChild(_barter);
        _combatControl.Pressed += () => CombatControlRequested?.Invoke();
        _compactLayout.AddChild(_combatControl);
        AddChild(_compactLayout);
        GetOkButton().Hide();

        WindowInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
            if (key.PhysicalKeycode == Key.Escape)
            {
                SetInputAsHandled();
                EmitSignal(SignalName.Canceled);
                return;
            }
            int index = key.Keycode switch
            {
                >= Key.Key1 and <= Key.Key9 => (int)(key.Keycode - Key.Key1),
                >= Key.Kp1 and <= Key.Kp9 => (int)(key.Keycode - Key.Kp1),
                _ => -1
            };
            if (index >= 0 && index < _optionTexts.Count)
            {
                SetInputAsHandled();
                Choose(index);
            }
        };
    }

    /// <summary>Switches this dialogue window to the classic 640x480 Fallout 2 console with a live 3D world cutout.</summary>
    public void ConfigureClassicStage(World3D? world3D, Vector3 playerPos, Vector3 npcPos, float yaw, float pitch, uint cullMask, TalkingHeadModSources? sources)
    {
        if (!_classicMode) BuildClassicStage();
        _classicMode = true;
        _compactLayout.Visible = false;
        if (_host != null) _host.Visible = true;

        Borderless = true;
        TransparentBg = true;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_border", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_unfocused_border", new StyleBoxEmpty());

        _worldCutout?.Configure(world3D, playerPos, npcPos, yaw, pitch, cullMask);
        if (_worldCutout != null) _worldCutout.Visible = _worldCutout.HasWorld;

        if (sources != null && sources.TryReadBase("color.pal", out byte[]? palette) && palette != null)
        {
            if (_lowerChrome != null && sources.TryReadBase("art/intrface/di_talk.frm", out byte[]? talkBytes) && talkBytes != null)
                _lowerChrome.Texture = OwnTexture(TalkingHeadArt.DecodeStaticFrm(talkBytes, palette));
            if (_classicBarterDot != null)
            {
                if (sources.TryReadBase("art/intrface/di_rdbt1.frm", out byte[]? r1) && r1 != null)
                    _classicBarterDot.TextureNormal = OwnTexture(TalkingHeadArt.DecodeStaticFrm(r1, palette));
                if (sources.TryReadBase("art/intrface/di_rdbt2.frm", out byte[]? r2) && r2 != null)
                    _classicBarterDot.TexturePressed = OwnTexture(TalkingHeadArt.DecodeStaticFrm(r2, palette));
            }
        }
        LayoutClassicStage();
    }

    private void BuildClassicStage()
    {
        _host = new Control { Name = "ClassicDialogueHost" };
        AddChild(_host);
        _host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _stage = new Control { Name = "ClassicDialogueStage", Size = new Vector2(BaseWidth, BaseHeight) };
        _host.AddChild(_stage);

        _worldCutout = new DialogueWorldCutoutView
        {
            Name = "ClassicDialogueWorldCutout",
            Position = new Vector2(126, 17),
            Size = new Vector2(TalkingHeadArt.HeadViewportWidth, TalkingHeadArt.HeadViewportHeight)
        };
        _stage.AddChild(_worldCutout);

        _upperChrome = new TextureRect
        {
            Name = "ClassicDialogueUpperChrome",
            Position = Vector2.Zero,
            Size = new Vector2(BaseWidth, BaseHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = ClassicInterfaceAssets.GetAsset("hrp:art/intrface/hr_alltlk").Texture
        };
        _stage.AddChild(_upperChrome);

        _lowerChrome = new TextureRect
        {
            Name = "ClassicDialogueLowerChrome",
            Position = new Vector2(0, 290),
            Size = new Vector2(BaseWidth, 190),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _stage.AddChild(_lowerChrome);

        _classicReplies = new RichTextLabel
        {
            Name = "ClassicDialogueReplies",
            BbcodeEnabled = false,
            ScrollActive = true,
            FitContent = false,
            Position = new Vector2(142, 230),
            Size = new Vector2(368, 52)
        };
        ClassicUiFonts.Apply(_classicReplies, 101);
        _classicReplies.AddThemeColorOverride("default_color", ClassicUiFonts.Green);
        _classicReplies.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _stage.AddChild(_classicReplies);

        var replyUp = new TextureButton
        {
            Name = "ClassicDialogueReplyUp",
            Position = new Vector2(515, 224),
            Size = new Vector2(23, 24),
            FocusMode = Control.FocusModeEnum.None,
            TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_up1").Texture,
            TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_up2").Texture
        };
        replyUp.Pressed += () => ScrollReplies(-26);
        _stage.AddChild(replyUp);

        var replyDown = new TextureButton
        {
            Name = "ClassicDialogueReplyDown",
            Position = new Vector2(515, 255),
            Size = new Vector2(24, 25),
            FocusMode = Control.FocusModeEnum.None,
            TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_down1").Texture,
            TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_down2").Texture
        };
        replyDown.Pressed += () => ScrollReplies(26);
        _stage.AddChild(replyDown);

        _classicBarterStatus = new Label
        {
            Name = "ClassicDialogueBarterStatus",
            Text = "---",
            Position = new Vector2(18, 304),
            Size = new Vector2(72, 54),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        ClassicUiFonts.Apply(_classicBarterStatus, 101);
        _classicBarterStatus.AddThemeColorOverride("font_color", ClassicUiFonts.Green);
        _stage.AddChild(_classicBarterStatus);

        _classicOptionScroll = new ScrollContainer
        {
            Name = "ClassicDialogueOptionScroll",
            Position = new Vector2(128, 332),
            Size = new Vector2(382, 120),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _classicOptionScroll.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _classicOptionList = new VBoxContainer { Name = "ClassicDialogueOptionList", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _classicOptionList.AddThemeConstantOverride("separation", 4);
        _classicOptionScroll.AddChild(_classicOptionList);
        _stage.AddChild(_classicOptionScroll);

        _classicBarterDot = new TextureButton
        {
            Name = "ClassicDialogueBarterDot",
            Position = new Vector2(590, 333),
            Size = new Vector2(14, 14),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            Visible = false
        };
        _stage.AddChild(_classicBarterDot);

        _classicBarterButton = new Button
        {
            Name = "ClassicDialogueBarterButton",
            Position = new Vector2(558, 315),
            Size = new Vector2(64, 48),
            Flat = true,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = "Abrir Escambo (Barter)",
            Visible = false
        };
        StyleTransparentHotspot(_classicBarterButton);
        _classicBarterButton.Pressed += () => BarterRequested?.Invoke();
        _stage.AddChild(_classicBarterButton);

        _classicCombatControlButton = new Button
        {
            Name = "ClassicDialogueCombatControlButton",
            Position = new Vector2(500, 372),
            Size = new Vector2(130, 22),
            Text = "Controle de combate",
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = "Controle de combate do companheiro (disposição e escolhas personalizadas)",
            Visible = _combatControl.Visible
        };
        ClassicUiFonts.Apply(_classicCombatControlButton, 101);
        _classicCombatControlButton.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        _classicCombatControlButton.AddThemeColorOverride("font_hover_color", ClassicUiFonts.Green);
        StyleTransparentHotspot(_classicCombatControlButton);
        _classicCombatControlButton.Pressed += () => CombatControlRequested?.Invoke();
        _stage.AddChild(_classicCombatControlButton);

        var closeBtn = new Button
        {
            Name = "ClassicDialogueCloseBtn",
            Position = new Vector2(604, 8),
            Size = new Vector2(28, 22),
            Text = "×",
            Flat = true,
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = "Fechar diálogo (Esc)"
        };
        ClassicUiFonts.Apply(closeBtn, 101);
        closeBtn.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        closeBtn.AddThemeColorOverride("font_hover_color", ClassicUiFonts.Green);
        StyleTransparentHotspot(closeBtn);
        closeBtn.Pressed += () => EmitSignal(SignalName.Canceled);
        _stage.AddChild(closeBtn);

        SizeChanged += LayoutClassicStage;
        _host.Resized += LayoutClassicStage;
        CallDeferred(nameof(LayoutClassicStage));
    }

    private void LayoutClassicStage()
    {
        if (!_classicMode || _host == null || _stage == null) return;
        Vector2 avail = _host.Size;
        if (avail.X < 64 || avail.Y < 64) avail = new Vector2(Size.X, Size.Y);
        float scale = Math.Clamp(MathF.Min(avail.X / BaseWidth, avail.Y / BaseHeight), 0.75f, 2.0f);
        _stage.Scale = new Vector2(scale, scale);
        _stage.Position = (avail - new Vector2(BaseWidth, BaseHeight) * scale) * 0.5f;
    }

    private void ScrollReplies(int delta)
    {
        if (_classicReplies?.GetVScrollBar() is not { } bar) return;
        bar.Value = Math.Clamp(bar.Value + delta, bar.MinValue, bar.MaxValue);
    }

    public void SetCombatControlAvailable(bool available)
    {
        _combatControl.Visible = available;
        if (_classicCombatControlButton != null) _classicCombatControlButton.Visible = available;
    }

    public void SetBarterAvailable(bool available)
    {
        _barter.Visible = available;
        if (_classicBarterButton != null) _classicBarterButton.Visible = available;
        if (_classicBarterDot != null) _classicBarterDot.Visible = available;
        if (_classicBarterStatus != null) _classicBarterStatus.Text = available ? "$0" : "---";
    }

    public void ShowNode(string speaker, string reply, IReadOnlyList<string> options)
    {
        Title = speaker;
        _speaker.Text = speaker;
        _reply.Text = reply;
        _optionTexts.Clear();
        _optionTexts.AddRange(options);

        if (_classicMode && _classicReplies != null && _classicOptionList != null)
        {
            _classicReplies.Text = reply;
            if (_classicReplies.GetVScrollBar() is { } bar) bar.Value = 0;
            foreach (Node child in _classicOptionList.GetChildren()) { _classicOptionList.RemoveChild(child); child.QueueFree(); }
            for (int i = 0; i < options.Count; i++)
            {
                int index = i;
                var button = new Button
                {
                    Name = $"DialogueOption{i}",
                    Text = $"• {options[i]}",
                    Alignment = HorizontalAlignment.Left,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                    Flat = true,
                    FocusMode = Control.FocusModeEnum.None,
                    MouseDefaultCursorShape = Control.CursorShape.PointingHand
                };
                ClassicUiFonts.Apply(button, 101);
                button.AddThemeColorOverride("font_color", ClassicUiFonts.Green);
                button.AddThemeColorOverride("font_hover_color", new Color("e8ffb8"));
                button.AddThemeColorOverride("font_pressed_color", ClassicUiFonts.Gold);
                StyleTransparentHotspot(button);
                button.Pressed += () => OptionChosen?.Invoke(index);
                _classicOptionList.AddChild(button);
            }
            return;
        }

        foreach (Node child in _options.GetChildren()) { _options.RemoveChild(child); child.QueueFree(); }
        for (int i = 0; i < options.Count; i++)
        {
            int index = i;
            var button = new Button
            {
                Name = $"DialogueOption{i}",
                Text = $"{i + 1}. {options[i]}",
                Alignment = HorizontalAlignment.Left,
                Flat = true,
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            button.Pressed += () => OptionChosen?.Invoke(index);
            _options.AddChild(button);
        }
    }

    public void Choose(int index) { if (index >= 0 && index < _optionTexts.Count) OptionChosen?.Invoke(index); }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.PhysicalKeycode == Key.Escape) { GetViewport().SetInputAsHandled(); EmitSignal(SignalName.Canceled); return; }
            if (key.Keycode is >= Key.Key1 and <= Key.Key9)
            {
                int index = (int)(key.Keycode - Key.Key1);
                if (index < _optionTexts.Count) { GetViewport().SetInputAsHandled(); Choose(index); }
            }
        }
    }

    private ImageTexture OwnTexture(DecodedFrmFrame decoded)
    {
        using var img = Image.CreateFromData(decoded.Width, decoded.Height, false, Image.Format.Rgba8, decoded.Rgba);
        var tex = ImageTexture.CreateFromImage(img);
        _ownedTextures.Add(tex);
        return tex;
    }

    private static void StyleTransparentHotspot(Button button)
    {
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("normal", empty);
        button.AddThemeStyleboxOverride("hover", empty);
        button.AddThemeStyleboxOverride("pressed", empty);
        button.AddThemeStyleboxOverride("focus", empty);
        button.AddThemeStyleboxOverride("disabled", empty);
    }

    public override void _ExitTree()
    {
        foreach (var tex in _ownedTextures) tex.Dispose();
        _ownedTextures.Clear();
    }
}
