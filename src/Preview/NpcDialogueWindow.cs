using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Generalized classic Fallout 2 dialogue window (<c>hr_alltlk.png</c> + <c>di_talk.frm</c>, 640x480 stage).
/// Renders a live animated <see cref="TalkingHeadView"/> with decoded <c>.acm</c> voice audio + <c>.lip</c> mouth
/// synchronization when the NPC has Talking Head assets (e.g. Hakunin's <c>art/heads/hakun*.frm</c> +
/// <c>sound/speech/hakun/*.acm</c>), or a crisp classic dossier header for non-talking-head Arroyo NPCs
/// (Mynoc, Nagor, Morlis, Jordan, Lucas, Feargus, Klint), with <c>REVIEW</c> transcript and wired <c>BARTER</c>.
/// </summary>
public partial class NpcDialogueWindow : AcceptDialog
{
    private const float BaseWidth = 640f;
    private const float BaseHeight = 480f;

    private readonly Control _host = new() { Name = "NpcDialogueHost" };
    private readonly Control _stage = new() { Name = "NpcDialogueStage", Size = new Vector2(BaseWidth, BaseHeight) };
    private readonly TalkingHeadView _talkingHead = new() { Name = "NpcTalkingHeadView", Position = new Vector2(126, 17) };
    private readonly DialogueWorldCutoutView _worldCutout = new()
    {
        Name = "NpcWorldCutoutView",
        Position = new Vector2(126, 17),
        Size = new Vector2(TalkingHeadArt.HeadViewportWidth, TalkingHeadArt.HeadViewportHeight),
        Visible = false
    };
    private readonly PanelContainer _classicHeader = new()
    {
        Name = "NpcClassicHeader",
        Position = new Vector2(126, 17),
        Size = new Vector2(TalkingHeadArt.HeadViewportWidth, TalkingHeadArt.HeadViewportHeight),
        Visible = false
    };
    private readonly Label _headerName = new() { Name = "NpcHeaderName" };
    private readonly Label _headerSubtitle = new() { Name = "NpcHeaderSubtitle" };
    private readonly Label _headerExamine = new() { Name = "NpcHeaderExamine", AutowrapMode = TextServer.AutowrapMode.WordSmart };

    private readonly TextureRect _upperChrome = new() { Name = "NpcUpperChrome", Position = Vector2.Zero, Size = new Vector2(BaseWidth, BaseHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly TextureRect _lowerChrome = new() { Name = "NpcLowerChrome", Position = new Vector2(0, 290), Size = new Vector2(BaseWidth, 190), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly RichTextLabel _replies = new()
    {
        Name = "NpcReplies",
        BbcodeEnabled = false,
        ScrollActive = true,
        FitContent = false,
        Position = new Vector2(142, 230),
        Size = new Vector2(368, 52)
    };
    private readonly TextureButton _replyUp = new() { Name = "NpcReplyUp", Position = new Vector2(515, 224), Size = new Vector2(23, 24) };
    private readonly TextureButton _replyDown = new() { Name = "NpcReplyDown", Position = new Vector2(515, 255), Size = new Vector2(24, 25) };
    private readonly Label _barterStatus = new()
    {
        Name = "NpcBarterStatus",
        Text = "$0",
        Position = new Vector2(18, 304),
        Size = new Vector2(72, 54),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ScrollContainer _optionScroll = new()
    {
        Name = "NpcOptionScroll",
        Position = new Vector2(128, 332),
        Size = new Vector2(382, 120)
    };
    private readonly VBoxContainer _optionList = new() { Name = "NpcOptionList", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _reviewButton = new() { Name = "NpcReviewButton", Position = new Vector2(10, 405), Size = new Vector2(66, 56), TooltipText = "Rever histórico do diálogo" };
    private readonly TextureButton _barterDot = new() { Name = "NpcBarterDot", Position = new Vector2(590, 333), Size = new Vector2(14, 14), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Button _barterButton = new() { Name = "NpcBarterButton", Position = new Vector2(558, 315), Size = new Vector2(64, 48), TooltipText = "Abrir Escambo (Barter)" };
    private readonly Button _closeHotspot = new() { Name = "NpcCloseButton", Position = new Vector2(604, 8), Size = new Vector2(28, 22), Text = "×", TooltipText = "Fechar diálogo (Esc)" };

    private readonly PanelContainer _reviewPanel = new() { Name = "NpcReviewPanel", Visible = false, Position = new Vector2(68, 24), Size = new Vector2(504, 432) };
    private readonly VBoxContainer _reviewRows = new() { Name = "NpcReviewRows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };

    private readonly AudioStreamPlayer _audioPlayer = new() { Name = "NpcAudioPlayer", Bus = "Master" };
    private readonly List<Button> _optionButtons = new();
    private readonly List<ImageTexture> _ownedTextures = new();
    private readonly Dictionary<string, (AudioStreamWav? Stream, DecodedAudio? Audio, LipSyncData? Lip)> _audioCache = new(StringComparer.OrdinalIgnoreCase);

    private INpcDialogueSession? _session;
    private TalkingHeadModSources? _sources;
    private double _speechElapsed;
    private double _currentAudioDuration;
    private bool _audioActive;
    private string? _currentVoiceKey;

    public Action? BarterRequested;
    public Action<string>? UiSfxRequested;

    public bool HasTalkingHead => _talkingHead.HasAssets;
    public bool HasWorldCutout => _worldCutout.HasWorld && _worldCutout.Visible;
    public bool ClassicHeaderVisible => !HasTalkingHead && (_classicHeader.Visible || _worldCutout.Visible);
    public string ReplyText => _replies.Text;
    public string? CurrentVoiceKey => _currentVoiceKey;
    public int LastAudioSampleCount { get; private set; }
    public bool HasActiveLipSync { get; private set; }
    public int OptionCount => _optionButtons.Count;
    public bool ReviewVisible => _reviewPanel.Visible;
    public bool ReadableLayout =>
        _replies.GetGlobalRect().Size is { X: >= 280, Y: >= 45 }
        && _optionScroll.GetGlobalRect().Size is { X: >= 280, Y: >= 90 };

    public override void _Ready()
    {
        Title = "Diálogo";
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

        VisibilityChanged += () => { if (!Visible) StopVoice(); };
        SizeChanged += LayoutStage;
        _host.Resized += LayoutStage;
        CallDeferred(nameof(LayoutStage));
    }

    private void BuildStage()
    {
        _host.AddChild(_stage);
        _stage.AddChild(_talkingHead);
        _stage.AddChild(_worldCutout);

        var headerBg = new StyleBoxFlat
        {
            BgColor = new Color("0b120c"),
            BorderColor = new Color("355238"),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 18,
            ContentMarginTop = 18,
            ContentMarginRight = 18,
            ContentMarginBottom = 16
        };
        _classicHeader.AddThemeStyleboxOverride("panel", headerBg);
        var headerBox = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        headerBox.AddThemeConstantOverride("separation", 8);
        ApplyClassicFont(_headerName, ClassicUiFonts.Gold, 103);
        ApplyClassicFont(_headerSubtitle, ClassicUiFonts.Green, 101);
        ApplyClassicFont(_headerExamine, new Color("c4d6b8"), 101);
        headerBox.AddChild(_headerName);
        headerBox.AddChild(_headerSubtitle);
        headerBox.AddChild(new HSeparator());
        headerBox.AddChild(_headerExamine);
        _classicHeader.AddChild(headerBox);
        _stage.AddChild(_classicHeader);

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

        ApplyClassicFont(_barterStatus, ClassicUiFonts.Green, 101);
        _stage.AddChild(_barterStatus);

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

    public void Bind(INpcDialogueSession session, TalkingHeadModSources? sources)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _sources = sources;
        ClearMediaTextures();
        _audioCache.Clear();
        Title = session.Npc.DisplayName;

        _headerName.Text = session.Npc.DisplayName.ToUpperInvariant();
        _headerSubtitle.Text = session.Npc.Subtitle;
        _headerExamine.Text = session.ExamineText;
        _barterStatus.Text = session.SupportsBarter ? "$0" : "---";

        TalkingHeadAssets? headAssets = null;
        if (sources != null && !string.IsNullOrWhiteSpace(session.Npc.TalkingHeadPrefix))
        {
            string bg = session.Npc.TalkingHeadBackground ?? "art/backgrnd/tent.frm";
            headAssets = TalkingHeadArt.LoadHead(sources, session.Npc.TalkingHeadPrefix, bg);
        }
        _talkingHead.Configure(headAssets);
        _talkingHead.Visible = headAssets != null;
        UpdateNonHeadViewport();

        if (sources != null && sources.TryReadBase("color.pal", out byte[]? palette) && palette != null)
        {
            if (sources.TryReadBase("art/intrface/di_talk.frm", out byte[]? talkBytes) && talkBytes != null)
                _lowerChrome.Texture = OwnTexture(TalkingHeadArt.DecodeStaticFrm(talkBytes, palette));
            if (sources.TryReadBase("art/intrface/di_rdbt1.frm", out byte[]? r1) && r1 != null)
                _barterDot.TextureNormal = OwnTexture(TalkingHeadArt.DecodeStaticFrm(r1, palette));
            if (sources.TryReadBase("art/intrface/di_rdbt2.frm", out byte[]? r2) && r2 != null)
                _barterDot.TexturePressed = OwnTexture(TalkingHeadArt.DecodeStaticFrm(r2, palette));
        }

        RefreshFromSession(playVoice: true);
        LayoutStage();
    }

    /// <summary>Configures the live 3D world cutout inside the CRT frame for NPCs without a Talking Head.</summary>
    public void ConfigureWorldCutout(World3D? world3D, Vector3 playerPos, Vector3 npcPos, float yaw, float pitch, uint cullMask)
    {
        _worldCutout.Configure(world3D, playerPos, npcPos, yaw, pitch, cullMask);
        UpdateNonHeadViewport();
    }

    private void UpdateNonHeadViewport()
    {
        bool hasHead = _talkingHead.HasAssets;
        bool useCutout = !hasHead && _worldCutout.HasWorld;
        _worldCutout.Visible = useCutout;
        _classicHeader.Visible = !hasHead && !useCutout;
    }

    public bool SelectOption(int index)
    {
        if (_session == null) return false;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonPress);
        if (!_session.Choose(index)) return false;
        if (_session.Current.Closed)
        {
            StopVoice();
            EmitSignal(Window.SignalName.CloseRequested);
            return true;
        }
        RefreshFromSession(playVoice: true);
        return true;
    }

    public void ToggleReview()
    {
        _reviewPanel.Visible = !_reviewPanel.Visible;
        _optionScroll.Visible = !_reviewPanel.Visible;
    }

    public void PressBarter() => OnBarterPressed();

    private void OnBarterPressed()
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonPress);
        if (!_session.SupportsBarter || BarterRequested == null)
        {
            _replies.Text = $"{_session.Npc.DisplayName} não tem interesse em negociar agora.";
            return;
        }
        StopVoice();
        BarterRequested.Invoke();
    }

    private void RefreshFromSession(bool playVoice)
    {
        if (_session == null) return;
        NpcDialogueNodeView node = _session.Current;
        _replies.Text = node.ReplyText;
        _replies.ScrollToLine(0);

        foreach (Node old in _optionList.GetChildren())
        {
            _optionList.RemoveChild(old);
            old.QueueFree();
        }
        _optionButtons.Clear();

        for (int i = 0; i < node.Options.Count; i++)
        {
            int idx = i;
            NpcDialogueOption opt = node.Options[i];
            var btn = new Button
            {
                Name = $"NpcOption_{i}",
                Text = $"• {opt.Text}",
                Alignment = HorizontalAlignment.Left,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Flat = true,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            ApplyClassicFont(btn, ClassicUiFonts.Green, 101);
            btn.AddThemeColorOverride("font_hover_color", ClassicUiFonts.Gold);
            btn.AddThemeColorOverride("font_pressed_color", ClassicUiFonts.Gold);
            btn.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
            btn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.10f, 0.16f, 0.10f, 0.55f) });
            btn.AddThemeStyleboxOverride("pressed", new StyleBoxFlat { BgColor = new Color(0.14f, 0.22f, 0.14f, 0.70f) });
            btn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
            btn.Pressed += () => SelectOption(idx);
            _optionList.AddChild(btn);
            _optionButtons.Add(btn);
        }

        RebuildReview(_session.Transcript);

        if (_talkingHead.HasAssets)
        {
            _talkingHead.SetMood(node.Mood);
            if (playVoice && !string.IsNullOrWhiteSpace(node.VoiceKey))
                PlayVoice(node.VoiceKey);
            else
                StopVoice();
        }
    }

    private void RebuildReview(IReadOnlyList<NpcDialogueTranscriptEntry> history)
    {
        foreach (Node child in _reviewRows.GetChildren())
        {
            _reviewRows.RemoveChild(child);
            child.QueueFree();
        }
        foreach (NpcDialogueTranscriptEntry entry in history)
        {
            var row = new HBoxContainer();
            var label = new Label
            {
                Text = $"{entry.Speaker}: {entry.Text}",
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            ApplyClassicFont(label, entry.Speaker == "Escolhido" ? ClassicUiFonts.Gold : ClassicUiFonts.Green, 101);
            row.AddChild(label);
            if (!string.IsNullOrWhiteSpace(entry.VoiceKey) && _talkingHead.HasAssets)
            {
                string key = entry.VoiceKey;
                var play = new Button { Text = "▶", TooltipText = "Ouvir fala novamente" };
                ApplyClassicFont(play, ClassicUiFonts.Gold, 101);
                play.Pressed += () => PlayVoice(key);
                row.AddChild(play);
            }
            _reviewRows.AddChild(row);
        }
    }

    public void PlayVoice(string voiceKey)
    {
        StopVoice();
        _currentVoiceKey = voiceKey;
        string? folder = _session?.Npc.SpeechFolder;
        if (_sources == null || string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(voiceKey)) return;

        string cacheKey = $"{folder}/{voiceKey}";
        if (!_audioCache.TryGetValue(cacheKey, out var cached))
        {
            AudioStreamWav? stream = null;
            if (_sources.TryReadSpeechAudio(folder, voiceKey, out DecodedAudio? audio, out LipSyncData? lip) && audio != null)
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
            _audioCache[cacheKey] = cached;
        }

        if (cached.Stream == null || cached.Audio == null) return;
        LastAudioSampleCount = cached.Audio.TotalSamples;
        HasActiveLipSync = cached.Lip != null;
        _currentAudioDuration = cached.Audio.DurationSeconds;
        _speechElapsed = 0;
        _audioActive = true;

        _audioPlayer.Stream = cached.Stream;
        _audioPlayer.Play();
        _talkingHead.StartSpeech(cached.Lip, GetCurrentSpeechSeconds, () => _audioActive);
    }

    public void StopVoice()
    {
        _audioActive = false;
        _speechElapsed = 0;
        _currentAudioDuration = 0;
        if (_audioPlayer.Playing) _audioPlayer.Stop();
        _talkingHead.StopSpeech();
    }

    public override void _Process(double delta)
    {
        if (!_audioActive) return;
        _speechElapsed += delta;
        if (_speechElapsed >= _currentAudioDuration && !_audioPlayer.Playing)
            StopVoice();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!Visible || @event is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.Escape)
        {
            if (_reviewPanel.Visible) ToggleReview();
            else EmitSignal(Window.SignalName.CloseRequested);
            GetViewport().SetInputAsHandled();
            return;
        }
        int num = key.Keycode switch
        {
            Key.Key1 => 0, Key.Key2 => 1, Key.Key3 => 2, Key.Key4 => 3, Key.Key5 => 4, _ => -1
        };
        if (num >= 0 && num < _optionButtons.Count && !_reviewPanel.Visible)
        {
            SelectOption(num);
            GetViewport().SetInputAsHandled();
        }
    }

    private double GetCurrentSpeechSeconds() =>
        _audioPlayer.Playing ? Math.Max(_speechElapsed, _audioPlayer.GetPlaybackPosition()) : _speechElapsed;

    private void ScrollReplies(double delta)
    {
        VScrollBar? bar = _replies.GetVScrollBar();
        if (bar != null) bar.Value = Math.Clamp(bar.Value + delta, 0, Math.Max(0, bar.MaxValue));
    }

    private void LayoutStage()
    {
        Vector2 hostSize = _host.Size;
        if (hostSize.X < 64 || hostSize.Y < 64) hostSize = Size;
        if (hostSize.X < 64 || hostSize.Y < 64) return;
        float scale = Math.Max(0.5f, Math.Min(hostSize.X / BaseWidth, hostSize.Y / BaseHeight));
        _stage.Scale = new Vector2(scale, scale);
        _stage.Position = new Vector2((hostSize.X - BaseWidth * scale) * 0.5f, (hostSize.Y - BaseHeight * scale) * 0.5f);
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
        _lowerChrome.Texture = null;
        _barterDot.TextureNormal = null;
        _barterDot.TexturePressed = null;
        foreach (ImageTexture tex in _ownedTextures) tex.Dispose();
        _ownedTextures.Clear();
    }

    private static byte[] ToPcm16Bytes(short[] samples)
    {
        byte[] bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), samples[i]);
        return bytes;
    }

    private static void ApplyClassicFont(Control control, Color color, int fontId)
    {
        ClassicUiFonts.Apply(control, fontId);
        control.AddThemeColorOverride("font_color", color);
        control.AddThemeColorOverride("default_color", color);
    }

    private static void MakeTransparentHotspot(Button button, string text)
    {
        button.Text = text;
        button.Flat = true;
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("normal", empty);
        button.AddThemeStyleboxOverride("hover", empty);
        button.AddThemeStyleboxOverride("pressed", empty);
        button.AddThemeStyleboxOverride("focus", empty);
    }

    public override void _ExitTree()
    {
        StopVoice();
        ClearMediaTextures();
    }
}
