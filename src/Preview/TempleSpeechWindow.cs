using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Full Fallout 2 Talking Heads dialogue screen for Cameron (<c>hr_alltlk.png</c> + <c>di_talk.frm</c> +
/// <c>art/heads/cam*.frm</c> + decoded <c>.acm</c> voice audio + <c>.lip</c> mouth sync + <c>REVIEW</c>
/// transcript), while preserving the bounded Speech rehearsal/audit drawer for regression checks.
/// </summary>
public partial class TempleSpeechWindow : AcceptDialog
{
    private const float BaseWidth = 640f;
    private const float BaseHeight = 480f;

    private readonly Control _host = new() { Name = "SpeechHost" };
    private readonly Control _stage = new() { Name = "TalkingHeadStage", Size = new Vector2(BaseWidth, BaseHeight) };
    private readonly TalkingHeadView _talkingHead = new() { Name = "TalkingHeadView", Position = new Vector2(126, 17) };
    private readonly TextureRect _upperChrome = new() { Name = "TalkUpperChrome", Position = Vector2.Zero, Size = new Vector2(BaseWidth, BaseHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly TextureRect _lowerChrome = new() { Name = "TalkLowerChrome", Position = new Vector2(0, 290), Size = new Vector2(BaseWidth, 190), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly RichTextLabel _replies = new()
    {
        Name = "SpeechReplies",
        BbcodeEnabled = false,
        ScrollActive = true,
        FitContent = false,
        Position = new Vector2(142, 224),
        Size = new Vector2(368, 58)
    };
    private readonly TextureButton _replyUp = new() { Name = "CameronReplyUp", Position = new Vector2(515, 224), Size = new Vector2(23, 24) };
    private readonly TextureButton _replyDown = new() { Name = "CameronReplyDown", Position = new Vector2(515, 255), Size = new Vector2(24, 25) };
    private readonly Label _barterAmount = new()
    {
        Name = "CameronBarterLabel",
        Text = "$0",
        Position = new Vector2(18, 304),
        Size = new Vector2(72, 54),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ScrollContainer _optionScroll = new()
    {
        Name = "CameronOptionScroll",
        Position = new Vector2(128, 332),
        Size = new Vector2(382, 120)
    };
    private readonly VBoxContainer _optionList = new() { Name = "CameronOptionList", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _reviewButton = new()
    {
        Name = "CameronReviewButton",
        Position = new Vector2(10, 405),
        Size = new Vector2(66, 56),
        TooltipText = "Rever histórico da conversa e ouvir falas"
    };
    private readonly TextureButton _barterDot = new()
    {
        Name = "CameronBarterDot",
        Position = new Vector2(590, 333),
        Size = new Vector2(14, 14),
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
    private readonly Button _barterButton = new()
    {
        Name = "CameronBarterButton",
        Position = new Vector2(558, 315),
        Size = new Vector2(64, 48),
        TooltipText = "Escambo"
    };
    private readonly Button _closeHotspot = new()
    {
        Name = "CameronCloseButton",
        Position = new Vector2(604, 8),
        Size = new Vector2(28, 22),
        Text = "×",
        TooltipText = "Fechar diálogo (Esc)"
    };
    private readonly Button _auditToggle = new()
    {
        Name = "CameronAuditToggle",
        Position = new Vector2(548, 446),
        Size = new Vector2(78, 22),
        Text = "ENSAIO",
        TooltipText = "Alternar painel de auditoria do ensaio Speech"
    };

    // Review overlay inside the 640x480 stage.
    private readonly PanelContainer _reviewPanel = new()
    {
        Name = "CameronReviewPanel",
        Visible = false,
        Position = new Vector2(68, 24),
        Size = new Vector2(504, 432)
    };
    private readonly VBoxContainer _reviewRows = new() { Name = "CameronReviewRows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    // Legacy rehearsal / audit drawer (preserved for self-checks and optional audit access).
    private readonly ColorRect _auditOverlay = new()
    {
        Name = "SpeechAuditOverlay",
        Visible = false,
        Color = new Color(0, 0, 0, .58f),
        MouseFilter = Control.MouseFilterEnum.Stop
    };
    private readonly PanelContainer _auditDrawer = new()
    {
        Name = "SpeechAuditDrawer",
        Visible = false,
        CustomMinimumSize = new Vector2(360, 0)
    };
    private readonly Button _choice = new()
    {
        Name = "SpeechChoice",
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        CustomMinimumSize = new Vector2(320, 32)
    };
    private readonly Button _restart = new() { Name = "SpeechRestart", Text = "Reiniciar" };
    private readonly Button _save = new() { Name = "SpeechSave", Text = "Salvar" };
    private readonly Button _load = new() { Name = "SpeechLoad", Text = "Carregar" };
    private readonly Button _departure = new() { Name = "SpeechDeparture", Text = "Ver saída no Templo" };
    private readonly Button _apply = new() { Name = "SpeechApplyWorld", Text = "Aplicar no mundo" };
    private readonly Label _progress = new() { Name = "SpeechProgress", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Label _status = new() { Name = "SpeechStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };

    private readonly AudioStreamPlayer _audioPlayer = new() { Name = "CameronAudioPlayer", Bus = "Master" };
    private readonly List<Button> _optionButtons = new();
    private readonly List<ImageTexture> _ownedTextures = new();
    private readonly Dictionary<string, (AudioStreamWav? Stream, DecodedAudio? Audio, LipSyncData? Lip)> _audioCache = new(StringComparer.OrdinalIgnoreCase);

    private TalkingHeadModSources? _modSources;
    private double _speechElapsed;
    private double _currentAudioDuration;
    private bool _audioActive;
    private string? _currentVoiceKey;

    public string ReplyText => _replies.Text;
    public string ChoiceText => _choice.Text;
    public string StatusText => _status.Text;
    public bool ReadableLayout =>
        _replies.GetGlobalRect().Size is { X: >= 280, Y: >= 50 }
        && _optionScroll.GetGlobalRect().Size is { X: >= 280, Y: >= 90 }
        && (!_talkingHead.Visible || _talkingHead.GetGlobalRect().Size is { X: >= 280, Y: >= 140 });

    public bool HasTalkingHead => _talkingHead.HasAssets;
    public string? CurrentVoiceKey => _currentVoiceKey;
    public int LastAudioSampleCount { get; private set; }
    public double LastAudioDurationSeconds { get; private set; }
    public int LastAudioPeak { get; private set; }
    /// <summary>SHA-256 of the first <see cref="AudioPrefixSamples"/> decoded samples (checks compare it with a reference decode).</summary>
    public string LastAudioPrefixSha256 { get; private set; } = "";
    public const int AudioPrefixSamples = 6144;
    public bool HasActiveLipSync { get; private set; }
    public int CurrentMouthFrame => _talkingHead.CurrentMouthFrame;
    public CameronHeadMood CurrentMood => _talkingHead.CurrentMood;
    public int LiveOptionCount => _optionButtons.Count;
    public bool ReviewVisible => _reviewPanel.Visible;
    public bool IsVoicePlaying => _audioActive;
    /// <summary>Optional handler wired by the dialogue host (PRL-03 Barter UI). When null, Cameron's trial refusal stays active.</summary>
    public Action? BarterRequested;

    public Action? ChooseRequested, RestartRequested, SaveRequested, LoadRequested, DepartureRequested, ApplyRequested;
    public Action<int>? LiveOptionRequested;
    public Action<string>? ReplayAudioRequested;

    public override void _Ready()
    {
        Title = "Cameron";
        Borderless = true;
        Unresizable = true;
        Exclusive = true;
        Transient = true;
        MinSize = new Vector2I(640, 480);
        Size = new Vector2I(896, 672);
        TransparentBg = true;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_border", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_unfocused_border", new StyleBoxEmpty());
        GetOkButton().Hide();

        AddChild(_audioPlayer);
        AddChild(_host);
        _host.SetAnchorsPreset(Control.LayoutPreset.FullRect);

        BuildStage();
        BuildReviewPanel();
        BuildAuditDrawer();

        VisibilityChanged += OnVisibilityChanged;
        SizeChanged += LayoutStage;
        _host.Resized += LayoutStage;
        CallDeferred(nameof(LayoutStage));
    }

    private void BuildStage()
    {
        _host.AddChild(_stage);
        _stage.Scale = new Vector2(1.32f, 1.32f);

        _stage.AddChild(_talkingHead);

        _upperChrome.Texture = ClassicInterfaceAssets.GetAsset("hrp:art/intrface/hr_alltlk").Texture;
        _stage.AddChild(_upperChrome);
        _stage.AddChild(_lowerChrome);

        ApplyClassicFont(_replies, ClassicUiFonts.Green, 101);
        _replies.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _stage.AddChild(_replies);

        _replyUp.TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_up1").Texture;
        _replyUp.TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_up2").Texture;
        _replyUp.Pressed += () => ScrollReplies(-26);
        _stage.AddChild(_replyUp);

        _replyDown.TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_down1").Texture;
        _replyDown.TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/di_down2").Texture;
        _replyDown.Pressed += () => ScrollReplies(26);
        _stage.AddChild(_replyDown);

        ApplyClassicFont(_barterAmount, ClassicUiFonts.Green, 101);
        _stage.AddChild(_barterAmount);

        _optionScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        _optionScroll.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _optionScroll.AddChild(_optionList);
        _stage.AddChild(_optionScroll);

        MakeTransparentHotspot(_reviewButton, string.Empty);
        _reviewButton.Pressed += ToggleReview;
        _stage.AddChild(_reviewButton);

        _stage.AddChild(_barterDot);
        MakeTransparentHotspot(_barterButton, string.Empty);
        _barterButton.Pressed += OnBarterPressed;
        _stage.AddChild(_barterButton);

        ApplyClassicFont(_closeHotspot, ClassicUiFonts.Gold, 101);
        MakeTransparentHotspot(_closeHotspot, "×");
        _closeHotspot.AddThemeColorOverride("font_hover_color", ClassicUiFonts.Green);
        _closeHotspot.Pressed += () => EmitSignal(Window.SignalName.CloseRequested);
        _stage.AddChild(_closeHotspot);

        ApplyClassicFont(_auditToggle, ClassicUiFonts.Gold, 101);
        MakeTransparentHotspot(_auditToggle, "ENSAIO");
        _auditToggle.AddThemeColorOverride("font_hover_color", ClassicUiFonts.Green);
        _auditToggle.Pressed += () => SetAuditDrawerVisible(!_auditDrawer.Visible);
        _stage.AddChild(_auditToggle);
    }

    private void BuildReviewPanel()
    {
        var boxStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.06f, 0.04f, 0.96f),
            BorderColor = ClassicUiFonts.Gold,
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 10,
            ContentMarginTop = 10,
            ContentMarginRight = 10,
            ContentMarginBottom = 10
        };
        _reviewPanel.AddThemeStyleboxOverride("panel", boxStyle);

        var root = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var header = new HBoxContainer();
        var title = new Label { Text = "REVIEW · REGISTRO DO DIÁLOGO", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        ApplyClassicFont(title, ClassicUiFonts.Gold, 103);
        var closeReview = new Button { Text = "VOLTAR" };
        ApplyClassicFont(closeReview, ClassicUiFonts.Green, 101);
        closeReview.Pressed += ToggleReview;
        header.AddChild(title);
        header.AddChild(closeReview);
        root.AddChild(header);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(_reviewRows);
        root.AddChild(scroll);

        _reviewPanel.AddChild(root);
        _stage.AddChild(_reviewPanel);
    }

    private void BuildAuditDrawer()
    {
        _auditOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _auditOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                SetAuditDrawerVisible(false);
        };
        _host.AddChild(_auditOverlay);

        _auditDrawer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        var root = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 8);

        var headRow = new HBoxContainer();
        var heading = new Label { Text = "Ensaio · Speech (Auditoria)", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var closeDrawer = new Button { Text = "Fechar" };
        closeDrawer.Pressed += () => SetAuditDrawerVisible(false);
        headRow.AddChild(heading);
        headRow.AddChild(closeDrawer);
        root.AddChild(headRow);
        root.AddChild(_progress);

        _choice.Pressed += () => ChooseRequested?.Invoke();
        _restart.Pressed += () => RestartRequested?.Invoke();
        _save.Pressed += () => SaveRequested?.Invoke();
        _load.Pressed += () => LoadRequested?.Invoke();
        _departure.Pressed += () => DepartureRequested?.Invoke();
        _apply.Pressed += () => ApplyRequested?.Invoke();

        root.AddChild(_choice);
        var row = new HBoxContainer();
        foreach (Button b in new[] { _restart, _save, _load }) row.AddChild(b);
        root.AddChild(row);
        var actions = new HBoxContainer();
        actions.AddChild(_departure);
        actions.AddChild(_apply);
        root.AddChild(actions);
        root.AddChild(_status);

        _auditDrawer.AddChild(root);
        _host.AddChild(_auditDrawer);
    }

    public void ConfigureMedia(TalkingHeadModSources? sources, bool inArroyoVillage)
    {
        _modSources = sources;
        ClearMediaTextures();
        _audioCache.Clear();

        if (sources == null)
        {
            _talkingHead.Configure(null);
            return;
        }

        string bgFrm = inArroyoVillage ? "art/backgrnd/wastelnd.frm" : "art/backgrnd/cave0001.frm";
        TalkingHeadAssets? camAssets = TalkingHeadArt.LoadHead(sources, "cam", bgFrm);
        _talkingHead.Configure(camAssets);

        if (sources.TryReadBase("color.pal", out byte[]? palette) && palette != null)
        {
            if (sources.TryReadBase("art/intrface/di_talk.frm", out byte[]? talkBytes) && talkBytes != null)
                _lowerChrome.Texture = OwnTexture(TalkingHeadArt.DecodeStaticFrm(talkBytes, palette));

            if (sources.TryReadBase("art/intrface/di_rdbt1.frm", out byte[]? r1) && r1 != null)
                _barterDot.TextureNormal = OwnTexture(TalkingHeadArt.DecodeStaticFrm(r1, palette));
            if (sources.TryReadBase("art/intrface/di_rdbt2.frm", out byte[]? r2) && r2 != null)
                _barterDot.TexturePressed = OwnTexture(TalkingHeadArt.DecodeStaticFrm(r2, palette));
        }
        LayoutStage();
    }

    private TempleSpeechProfile? _rehearsalProfile;
    private TempleSpeechText? _rehearsalText;

    public void Inspect(TempleSpeechProfile profile, TempleSpeechText text)
    {
        _rehearsalProfile = profile;
        _rehearsalText = text;
        _replies.Text = "";
        _choice.Text = "";
        _choice.Disabled = true;
        _apply.Disabled = true;
        _departure.Disabled = true;
        _save.Disabled = true;
        _load.Disabled = false;
        _progress.Text = "Aguardando consulta";
        _status.Text = "Ensaio em separado.";
    }

    public void Refresh(TempleSpeechDraft? draft, TempleSpeechState state)
    {
        if (draft == null || _rehearsalProfile == null || _rehearsalText == null)
        {
            _progress.Text = "Personagem sem perícia Speech marcada (ou INT < 4): use as opções do diálogo.";
            _status.Text = "Conversa completa ativa (use as opções numeradas, REVIEW ou [Done]).";
            _choice.Text = "";
            _choice.Disabled = true;
            return;
        }

        _progress.Text = state == TempleSpeechState.Accepted
            ? "Aceito em ensaio (5/5)"
            : $"Passo {draft.StepIndex + 1} de 5";
        _choice.Text = draft.ChoicesComplete ? "" : _rehearsalText.Message(_rehearsalProfile.Step(draft.StepIndex).ChoiceMessage);
        _choice.Disabled = draft.ChoicesComplete;
        _status.Text = state == TempleSpeechState.Accepted
            ? "Speech aceito no ensaio (L12=1, L13=2, M20=2, G10=2); a partida continua no mesmo lugar."
            : "Escolha o próximo passo do Speech; a partida continua no mesmo lugar.";
    }

    public void PersistenceActions(bool canSave, bool canLoad)
    {
        _save.Disabled = !canSave;
        _load.Disabled = !canLoad;
    }

    public void ApplyAction(bool canApply) => _apply.Disabled = !canApply;

    public void Notice(string text) => _status.Text = text;

    public void ShowConversationNode(
        CameronNodeView node,
        IReadOnlyList<CameronHistoryEntry> history,
        TempleSpeechDraft? draft,
        TempleSpeechState state,
        bool canDeparture,
        bool canApply,
        bool canSave,
        bool canLoad,
        bool playVoice = true)
    {
        // Primary Talking Head reply monitor shows the live conversation reply text.
        _replies.Text = node.ReplyText;
        _replies.ScrollToLine(0);

        RebuildOptions(node.Options);
        RebuildReview(history);

        _talkingHead.SetMood(node.Mood);
        if (playVoice && !string.IsNullOrWhiteSpace(node.VoiceKey))
            PlayVoice(node.VoiceKey);
        else
            StopVoice();

        // Synchronize the rehearsal audit drawer controls while preserving the live reply monitor.
        string savedReply = _replies.Text;
        Refresh(draft, state);
        _replies.Text = savedReply;
        PersistenceActions(canSave, canLoad);
        _departure.Disabled = !canDeparture;
        _apply.Disabled = !canApply;
    }

    public void Message(string text) => _status.Text = text;

    public void PressLiveOption(int index)
    {
        if (index >= 0 && index < _optionButtons.Count)
            LiveOptionRequested?.Invoke(index);
    }

    public void ToggleReview()
    {
        _reviewPanel.Visible = !_reviewPanel.Visible;
        _optionScroll.Visible = !_reviewPanel.Visible;
    }

    public void PlayVoice(string voiceKey)
    {
        StopVoice();
        _currentVoiceKey = voiceKey;
        if (_modSources == null || string.IsNullOrWhiteSpace(voiceKey)) return;

        if (!_audioCache.TryGetValue(voiceKey, out var cached))
        {
            AudioStreamWav? stream = null;
            if (_modSources.TryReadSpeechAudio(voiceKey, out DecodedAudio? audio, out LipSyncData? lip) && audio != null)
            {
                stream = new AudioStreamWav
                {
                    Format = AudioStreamWav.FormatEnum.Format16Bits,
                    MixRate = audio.SampleRate,
                    Stereo = audio.Channels > 1,
                    Data = audio.Pcm16LittleEndian
                };
            }
            cached = (stream, audio, lip);
            _audioCache[voiceKey] = cached;
        }

        if (cached.Audio != null)
        {
            LastAudioSampleCount = cached.Audio.TotalSamples;
            LastAudioDurationSeconds = cached.Audio.DurationSeconds;
            LastAudioPeak = ComputePeakPcm16(cached.Audio.Pcm16LittleEndian);
            byte[] pcm = cached.Audio.Pcm16LittleEndian;
            LastAudioPrefixSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pcm.AsSpan(0, Math.Min(pcm.Length, AudioPrefixSamples * 2)))).ToLowerInvariant();
            _currentAudioDuration = cached.Audio.DurationSeconds;
        }
        else
        {
            LastAudioSampleCount = 0;
            LastAudioDurationSeconds = 0;
            LastAudioPeak = 0;
            _currentAudioDuration = 0;
        }

        HasActiveLipSync = cached.Lip != null;
        _speechElapsed = 0.0;

        if (cached.Stream != null)
        {
            _audioPlayer.Stream = cached.Stream;
            _audioPlayer.Play();
            _audioActive = true;
            _talkingHead.StartSpeech(cached.Lip, CurrentPlaybackSeconds, () => _audioActive);
        }
    }

    public void StopVoice()
    {
        _audioActive = false;
        _speechElapsed = 0.0;
        if (_audioPlayer.Playing) _audioPlayer.Stop();
        _talkingHead.StopSpeech();
    }

    public override void _Process(double delta)
    {
        if (!_audioActive) return;

        _speechElapsed += delta;
        bool driverPlaying = _audioPlayer.Playing;
        if (!driverPlaying && _speechElapsed >= _currentAudioDuration)
        {
            _audioActive = false;
            _talkingHead.StopSpeech();
            return;
        }
        if (_currentAudioDuration > 0 && _speechElapsed >= _currentAudioDuration + 0.15)
        {
            _audioActive = false;
            if (driverPlaying) _audioPlayer.Stop();
            _talkingHead.StopSpeech();
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || @event is not InputEventKey { Pressed: true, Echo: false } key) return;

        if (key.Keycode == Key.Escape)
        {
            if (_reviewPanel.Visible) { ToggleReview(); GetViewport().SetInputAsHandled(); return; }
            if (_auditDrawer.Visible) { SetAuditDrawerVisible(false); GetViewport().SetInputAsHandled(); return; }
            EmitSignal(Window.SignalName.CloseRequested);
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_reviewPanel.Visible || _auditDrawer.Visible) return;

        int index = key.Keycode switch
        {
            Key.Key1 or Key.Kp1 => 0,
            Key.Key2 or Key.Kp2 => 1,
            Key.Key3 or Key.Kp3 => 2,
            Key.Key4 or Key.Kp4 => 3,
            Key.Key5 or Key.Kp5 => 4,
            _ => -1
        };
        if (index >= 0 && index < _optionButtons.Count)
        {
            LiveOptionRequested?.Invoke(index);
            GetViewport().SetInputAsHandled();
        }
    }

    private double CurrentPlaybackSeconds()
    {
        if (_audioPlayer.Playing)
        {
            double pos = _audioPlayer.GetPlaybackPosition() + Math.Max(0.0, AudioServer.GetTimeSinceLastMix());
            if (pos > 0.03) return pos;
        }
        return _speechElapsed;
    }

    private void RebuildOptions(IReadOnlyList<CameronOption> options)
    {
        foreach (Button old in _optionButtons)
        {
            _optionList.RemoveChild(old);
            old.QueueFree();
        }
        _optionButtons.Clear();

        for (int i = 0; i < options.Count; i++)
        {
            CameronOption opt = options[i];
            int captured = i;
            var btn = new Button
            {
                Name = $"CameronOption_{i}",
                Text = opt.IsDone ? $"  {opt.Text}" : $"{i + 1}. {opt.Text}",
                Alignment = HorizontalAlignment.Left,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                FocusMode = Control.FocusModeEnum.All
            };
            ApplyClassicFont(btn, ClassicUiFonts.Green, 101);
            btn.AddThemeColorOverride("font_hover_color", new Color("fbfbad"));
            btn.AddThemeColorOverride("font_focus_color", new Color("fbfbad"));
            btn.AddThemeColorOverride("font_pressed_color", Colors.White);
            MakeTransparentHotspot(btn, btn.Text);
            btn.Pressed += () => LiveOptionRequested?.Invoke(captured);

            _optionList.AddChild(btn);
            _optionButtons.Add(btn);
        }

        if (_optionScroll.GetVScrollBar() != null)
            _optionScroll.ScrollVertical = 0;
    }

    private void RebuildReview(IReadOnlyList<CameronHistoryEntry> history)
    {
        foreach (Node child in _reviewRows.GetChildren())
        {
            _reviewRows.RemoveChild(child);
            child.QueueFree();
        }

        foreach (CameronHistoryEntry entry in history)
        {
            var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            bool isNpc = string.Equals(entry.Speaker, "Cameron", StringComparison.Ordinal);
            var text = new Label
            {
                Text = $"{entry.Speaker}: {entry.Text}",
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            ApplyClassicFont(text, isNpc ? ClassicUiFonts.Green : new Color("fbfbad"), 101);
            row.AddChild(text);

            if (!string.IsNullOrWhiteSpace(entry.VoiceKey))
            {
                string key = entry.VoiceKey;
                var replay = new Button { Text = "Ouvir", TooltipText = $"Reproduzir áudio {key}" };
                ApplyClassicFont(replay, ClassicUiFonts.Gold, 101);
                replay.Pressed += () =>
                {
                    PlayVoice(key);
                    ReplayAudioRequested?.Invoke(key);
                };
                row.AddChild(replay);
            }
            _reviewRows.AddChild(row);
        }
    }

    private void ScrollReplies(int delta)
    {
        VScrollBar? bar = _replies.GetVScrollBar();
        if (bar != null)
            bar.Value = Math.Clamp(bar.Value + delta, 0, bar.MaxValue);
    }

    private void OnBarterPressed()
    {
        if (BarterRequested != null)
        {
            BarterRequested.Invoke();
            return;
        }
        _status.Text = "Cameron não negocia durante o desafio do Templo.";
    }

    private void SetAuditDrawerVisible(bool visible)
    {
        _auditOverlay.Visible = visible;
        _auditDrawer.Visible = visible;
    }

    private void LayoutStage()
    {
        Vector2 avail = _host.Size;
        if (avail.X < 64 || avail.Y < 64) avail = new Vector2(Size.X, Size.Y);
        float scale = Math.Clamp(MathF.Min(avail.X / BaseWidth, avail.Y / BaseHeight), 0.75f, 2.0f);
        _stage.Scale = new Vector2(scale, scale);
        _stage.Position = (avail - new Vector2(BaseWidth, BaseHeight) * scale) * 0.5f;
    }

    private void OnVisibilityChanged()
    {
        if (!Visible)
            StopVoice();
    }

    private ImageTexture OwnTexture(DecodedFrmFrame frame)
    {
        using var img = Image.CreateFromData(frame.Width, frame.Height, false, Image.Format.Rgba8, frame.Rgba);
        var tex = ImageTexture.CreateFromImage(img);
        _ownedTextures.Add(tex);
        return tex;
    }

    private void ClearMediaTextures()
    {
        foreach (ImageTexture tex in _ownedTextures) tex.Dispose();
        _ownedTextures.Clear();
    }

    private static int ComputePeakPcm16(byte[] pcm16)
    {
        int peak = 0;
        for (int i = 0; i + 1 < pcm16.Length; i += 2)
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16.AsSpan(i, 2));
            int abs = sample == short.MinValue ? 32768 : Math.Abs(sample);
            if (abs > peak) peak = abs;
        }
        return peak;
    }

    private static void ApplyClassicFont(Control control, Color color, int fontId)
    {
        ClassicUiFonts.Apply(control, fontId);
        if (control is RichTextLabel rtl)
            rtl.AddThemeColorOverride("default_color", color);
        else
            control.AddThemeColorOverride("font_color", color);
    }

    private static void MakeTransparentHotspot(Button button, string text)
    {
        button.Text = text;
        button.Flat = true;
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("normal", empty);
        button.AddThemeStyleboxOverride("hover", empty);
        button.AddThemeStyleboxOverride("pressed", empty);
        button.AddThemeStyleboxOverride("focus", empty);
        button.AddThemeStyleboxOverride("disabled", empty);
    }

    public override void _ExitTree()
    {
        StopVoice();
        ClearMediaTextures();
    }
}
