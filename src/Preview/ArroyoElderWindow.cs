using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class ArroyoElderWindow : AcceptDialog
{
    private readonly RichTextLabel _reply = new() { Name = "ElderReply", BbcodeEnabled = false, CustomMinimumSize = new(0, 58) };
    private readonly VBoxContainer _choices = new() { Name = "ElderChoices" };
    private readonly Label _status = new() { Name = "ElderStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Button _restart = new() { Name = "ElderRestart", Text = "Recomeçar consulta" };
    private readonly Button _questMode = new() { Name = "ElderQuestMode", Text = "Ramos de missão (Node015/Node007)",
        TooltipText = "Alterna entre o subconjunto pré-missão e os ramos auditados de missão e lembrete (Node015, Node007 e Node016)." };
    private readonly Button _commit = new() { Name = "ElderCommitWorld", Text = "Aplicar à partida", Visible = false,
        TooltipText = "Registra o fim da primeira conversa com a anciã na sessão ativa (GVAR_TALKED_TO_ELDER = 1 e reação)." };
    private readonly Button _barter = new() { Name = "ElderBarter", Text = "Escambo (Barter)",
        TooltipText = "Abre a janela de Escambo (Barter) com a Anciã de Arroyo." };
    private readonly Button _claimItems = new() { Name = "ElderClaimItems", Text = "Receber itens pendentes", Visible = false,
        TooltipText = "Receber as 152 tampinhas e o cantil que esta partida antiga ainda não entregou." };

    private readonly TalkingHeadView _talkingHead = new() { Name = "ElderTalkingHeadView", Position = new(126, 17), Visible = false };
    private readonly AudioStreamPlayer _audioPlayer = new() { Name = "ElderAudioPlayer", Bus = "Master" };
    private readonly Dictionary<string, (AudioStreamWav? Stream, DecodedAudio? Audio, LipSyncData? Lip)> _audioCache = new(StringComparer.OrdinalIgnoreCase);

    private ClassicNativeDialogCanvas? _native;
    private TalkingHeadModSources? _modSources;
    private MessageTextFile? _rawMessages;
    private double _speechElapsed;
    private double _currentAudioDuration;
    private bool _audioActive;
    private string? _currentVoiceKey;

    public Action<int>? ChoiceRequested;
    public Action? RestartRequested;
    public Action? QuestModeToggleRequested;
    public Action? CommitElderDialogueRequested;
    public Action? ClaimItemsRequested;
    public Action? BarterRequested;

    public void PendingItems(bool pending) => _claimItems.Visible = pending;
    public string ReplyText => _reply.Text;
    public string StatusText => _status.Text;
    public bool HasTalkingHead => _talkingHead.HasAssets;
    public string? CurrentVoiceKey => _currentVoiceKey;
    public int LastAudioSampleCount { get; private set; }
    public bool HasActiveLipSync { get; private set; }

    public override void _Ready()
    {
        Title = "Anciã · consulta original"; Exclusive = true; Transient = true; MinSize = new(580, 440); GetOkButton().Text = "Fechar consulta";
        ClassicInterfaceSkin.Apply(this, "dialogue", new Rect2());
        AddChild(_audioPlayer);

        var native = new ClassicNativeDialogCanvas(this, "dialogue", 148); AddChild(native);
        _native = native;
        native.AddChild(_talkingHead);
        // Place Talking Head behind hr_alltlk's bezel cutout (index 1: above black _base, below NativeArtwork).
        if (native.GetChildCount() > 2) native.MoveChild(_talkingHead, 1);

        native.AddChild(_reply);
        native.Place(_reply, new(146, 29, 354, 177), 14);
        native.Cover(new(136, 304, 380, 144));
        var choiceScroll = new ScrollContainer { Name = "ElderChoicesScroll", Position = new(144, 310), Size = new(364, 132), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        native.AddChild(choiceScroll); choiceScroll.AddChild(_choices); _choices.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _choices.AddThemeConstantOverride("separation", 4);

        // Classic BARTER hotspot over hr_alltlk's right barter button.
        var barterHotspot = new Button { Name = "ElderBarterHotspot", Position = new(558, 315), Size = new(64, 48), Flat = true, TooltipText = "Escambo (Barter)", MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        barterHotspot.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        barterHotspot.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
        barterHotspot.AddThemeStyleboxOverride("pressed", new StyleBoxEmpty());
        barterHotspot.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        barterHotspot.Pressed += () => BarterRequested?.Invoke();
        native.AddChild(barterHotspot);

        var overlay = ClassicNativeDialogCanvas.Overlay(this, "ElderAuditOverlay");
        var scroll = new ScrollContainer { Name = "ElderAuditDrawer", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; overlay.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; body.AddThemeConstantOverride("separation", 5); scroll.AddChild(body);
        body.AddThemeFontSizeOverride("font_size", 12);
        body.AddChild(new Label { Text = "Consultar os textos não altera a partida. Use Aplicar à partida para confirmar o resultado ou Receber itens pendentes para retirar uma entrega antiga.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color("e8c78d") });
        body.AddChild(_status);
        var actions = new HFlowContainer(); actions.AddChild(_restart); actions.AddChild(_questMode); actions.AddChild(_barter); actions.AddChild(_commit); actions.AddChild(_claimItems); body.AddChild(actions);
        void Layout()
        {
            scroll.Position = new(16, Size.Y - 142); scroll.Size = new(Size.X - 32, 96); native.Fit();
        }
        SizeChanged += Layout; Layout();
        VisibilityChanged += () => { if (!Visible) StopVoice(); };
        _restart.Pressed += () => RestartRequested?.Invoke();
        _questMode.Pressed += () => { if (!_questMode.Disabled) QuestModeToggleRequested?.Invoke(); };
        _barter.Pressed += () => BarterRequested?.Invoke();
        _commit.Pressed += () => { if (_commit.Visible && !_commit.Disabled) CommitElderDialogueRequested?.Invoke(); };
        _claimItems.Pressed += () => { if (_claimItems.Visible) ClaimItemsRequested?.Invoke(); };
    }

    /// <summary>Configures the vanilla Fallout 2 Arroyo Elder Talking Head (<c>art/heads/elder*.frm</c> + <c>tent.frm</c>) and <c>sound/speech/elder/*.acm/.lip</c> playback.</summary>
    public void ConfigureMedia(TalkingHeadModSources? sources, MessageTextFile? rawMessages)
    {
        _modSources = sources;
        _rawMessages = rawMessages;
        _audioCache.Clear();

        TalkingHeadAssets? assets = sources != null ? TalkingHeadArt.LoadHead(sources, "elder", "art/backgrnd/tent.frm") : null;
        _talkingHead.Configure(assets);
        _talkingHead.Visible = assets != null;
        if (_native != null)
        {
            // When the live Talking Head fills the top cutout (126,17,388x200), place the reply text cleanly in the classic reply monitor below it.
            _native.Place(_reply, assets != null ? new Rect2(142, 230, 368, 52) : new Rect2(146, 29, 354, 177), assets != null ? 12 : 14);
        }
    }

    public void Refresh(ArroyoElderConsultation consultation, ArroyoElderText text, bool canCommit = false, bool committed = false, bool canToggleQuestMode = true)
    {
        foreach (Node child in _choices.GetChildren()) { _choices.RemoveChild(child); child.QueueFree(); }
        var node = consultation.Current; _reply.Text = text.Message(node.Reply);
        _reply.ScrollToLine(0);

        if (_talkingHead.HasAssets)
        {
            CameronHeadMood mood = consultation.Procedure is "Node015" or "Node016" ? CameronHeadMood.Good
                : consultation.Procedure is "Node013" or "Node007" ? CameronHeadMood.Bad
                : CameronHeadMood.Neutral;
            _talkingHead.SetMood(mood);

            string? voiceKey = _rawMessages != null && _rawMessages.Entries.TryGetValue(node.Reply, out MessageText? entry) && !string.IsNullOrWhiteSpace(entry.Audio)
                ? entry.Audio.Trim()
                : null;
            if (!string.IsNullOrWhiteSpace(voiceKey)) PlayVoice(voiceKey);
            else StopVoice();
        }

        foreach (var choice in node.Choices)
        {
            int offset = choice.Offset;
            var choose = ChoiceRequested;
            string tooltip = choice.Supported ? "Continuar a consulta"
                : offset == 13814 ? "Indisponível: Área 11 ainda não conhecida no mapa-múndi (metarule(17, 11) == 0)."
                : offset is 13942 or 15794 or 17902 ? "Indisponível: Node009 lê/escreve local_var(10) fora do limite declarado (scripts.lst DeclaredLocals = 10)."
                : "Este trecho ainda não está disponível.";
            var button = new Button { Name = "ElderChoice" + offset, Text = text.Message(choice.Message), Disabled = consultation.Complete || !choice.Supported,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new(0, 48),
                TooltipText = tooltip };
            button.AddThemeFontSizeOverride("font_size", 14);
            button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
            button.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color("18251a") });
            _choices.AddChild(button); button.Pressed += () => { if (!button.Disabled) choose?.Invoke(offset); };
        }
        _questMode.Disabled = !canToggleQuestMode;
        _questMode.Text = consultation.QuestMode ? "Modo pré-missão" : "Ramos de missão (Node015/Node007)";
        _commit.Visible = canCommit; _commit.Disabled = !canCommit;
        _commit.TooltipText = consultation.QuestMode
            ? "Confirma o resultado da conversa. Ao aceitar a missão, recebe as tampinhas e o cantil uma única vez."
            : consultation.Repeat
                ? "Registra o resultado da conversa repetida (Node004) na sessão ativa e atualiza a reação da anciã."
                : "Registra o fim da primeira conversa com a anciã na sessão ativa (GVAR_TALKED_TO_ELDER = 1 e reação).";
        _status.Text = consultation.Complete ? canCommit
                ? consultation.QuestMode
                    ? $"Consulta de missão concluída ({consultation.Procedure}) · partida preservada · Aplicar à partida grava o estado auditado"
                    : consultation.Repeat
                        ? "Consulta repetida concluída (Node999) · partida preservada · Aplicar à partida atualiza a reação da anciã"
                        : "Consulta concluída (Node999) · partida preservada · Aplicar à partida grava GVAR 531=1"
                : $"Consulta concluída ({consultation.Procedure}) · partida preservada"
            : consultation.Repeat ? committed
                ? consultation.QuestCompleted
                    ? "Conversa repetida pós-missão (Node004, L7=1) · missão já concedida na sessão."
                    : "Conversa repetida (Node004) · primeira conversa já aplicada na sessão (GVAR 531=1)."
                : "Conversa repetida (Node004) · textos lidos da instalação original sem aplicar efeitos."
            : "Textos lidos da sua instalação original. Os efeitos da conversa não são aplicados.";
    }

    public void PlayVoice(string voiceKey)
    {
        StopVoice();
        _currentVoiceKey = voiceKey;
        if (_modSources == null || string.IsNullOrWhiteSpace(voiceKey)) return;

        if (!_audioCache.TryGetValue(voiceKey, out var cached))
        {
            AudioStreamWav? stream = null;
            if (_modSources.TryReadSpeechAudio("elder", voiceKey, out DecodedAudio? audio, out LipSyncData? lip) && audio != null)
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

        if (cached.Stream == null || cached.Audio == null) return;
        LastAudioSampleCount = cached.Audio.TotalSamples;
        HasActiveLipSync = cached.Lip != null;
        _currentAudioDuration = cached.Audio.DurationSeconds;
        _speechElapsed = 0;
        _audioActive = true;
        _audioPlayer.Stream = cached.Stream;
        _audioPlayer.Play();
        _talkingHead.StartSpeech(cached.Lip, () => _audioPlayer.Playing ? Math.Max(_speechElapsed, _audioPlayer.GetPlaybackPosition()) : _speechElapsed, () => _audioActive);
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

    public override void _ExitTree() => StopVoice();

    public void Notice(string text) => _status.Text = text;
}
