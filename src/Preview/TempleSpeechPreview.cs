using System.Linq;
using System;
using System.IO;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private TempleSpeechWindow? _speechWindow;
    private TempleSpeechDraft? _speechDraft;
    private BoundedScriptState? _speechState;
    private TempleSpeechProfile? _speechProfile;
    private CameronDialogueSession? _cameronSession;
    private string? _speechCheckpointOverride;
    private string SpeechCheckpointPath => _speechCheckpointOverride ?? ProjectSettings.GlobalizePath(_test
        ? "res://.local/checkpoints/temple-speech-test.json" : "res://.local/checkpoints/temple-speech.json");
    private string? SpeechBlockedReason()
    {
        if (_selected?.Source.Offset != CameronOffset || (_map?.Source.Sha256 != TempleBarrierEffectProposal.MapHash && !IsRpu) || _campaign?.CurrentMap != 3)
            return "Selecione o personagem do templo.";
        if (_walker == null || _elevation != 2 || _campaign.Location.Elevation != 2) return "Volte à elevação do personagem.";
        if (_campaign.TempleProgress != null) return "Conversa já aceita nesta partida. Use Saída do NPC para acompanhar a sequência.";
        if (_campaign.TempleDuel != TempleDuelOutcome.None) return "O desafio com Cameron já terminou.";
        if (_walker.Moving) return "Termine ou pare a caminhada antes de consultar a conversa.";
        if (!_speechGreeting && FalloutGrid.Distance(_walker.CurrentHex, _selected.Source.Header.Tile) > 1) return "Aproxime o personagem a um hex do NPC para consultar a conversa.";
        if (_directory == null || _objectText == null) return "Os textos originais da instalação não estão disponíveis.";
        return null;
    }
    private int SpeechIntelligence => _campaign?.Character.Effective.Intelligence ?? 5;
    private void RefreshSpeechAction()
    {
        RefreshActiveTempleHud();
        _hud.SpeechRequested = OpenSpeechConsultation;
        _hud.NpcApproachRequested = ApproachTempleNpc; _hud.DuelRequested = StartTempleDuel; _hud.TempleKeyRequested = UseTempleKeyOnSelection;
        bool actor = _selected?.Source.Offset == CameronOffset && (_map?.Source.Sha256 == TempleBarrierEffectProposal.MapHash || IsRpu);
        string? blocked = SpeechBlockedReason();
        _hud.SpeechAction(actor, blocked == null && !InspectorOpen, blocked ?? "Conversar com Cameron (Talking Head + áudio completo).");
        RefreshDuelAction(actor); RefreshTempleKeyAction();
        int? target = TempleNpcApproachTarget();
        _hud.NpcApproachAction(actor, target.HasValue && target != _walker?.CurrentHex,
            target.HasValue ? "Caminhar até um hex ao lado do NPC. A conversa é aberta separadamente."
                : "Requer a elevação 2, caminho livre, nenhuma caminhada ou janela aberta. Abra a porta final antes de se aproximar.");
    }
    // actemvil critter_p_proc's dialogue_system_enter (WorldSession.CameronGreetingRequest): within 6 hexes Cameron opens
    // his talk himself, once (LVAR 15). The dude stops at his next hex; the talk opens from where he stands.
    private bool _speechGreeting;
    private void OpenCameronGreeting()
    {
        if (_campaign?.CameronGreetingRequest is not { } key || InspectorOpen || _speechWindow != null || _elevation != 2) return;
        if (_walker?.Moving == true) { _walker.RequestStop(); return; }
        if (_layout?.Objects.FirstOrDefault(o => o.Source.Key == key) is not { } cameron) return;
        _campaign.TakeCameronGreetingRequest();
        SelectObject(cameron);
        _speechGreeting = true;
        try { OpenSpeechConsultation(); }
        finally { _speechGreeting = false; }
        GD.Print($"CAMERON_GREETING: talk opened at {FalloutGrid.Distance(_walker!.CurrentHex, cameron.Source.Header.Tile)} hex(es)");
    }
    private void CloseSpeechConsultation()
    {
        CloseNpcDeparture();
        _speechDraft?.Cancel(); _speechDraft = null; _speechState = null; _speechProfile = null; _cameronSession = null;
        if (_speechWindow != null) { _speechWindow.Hide(); _speechWindow.QueueFree(); _speechWindow = null; }
        RefreshSpeechAction();
    }
    private void OpenSpeechConsultation()
    {
        if (_speechWindow?.Visible == true) { CloseSpeechConsultation(); return; }
        if (InspectorOpen) return;
        string? blocked = SpeechBlockedReason();
        if (blocked != null) { NavigationStatus(blocked); return; }
        try
        {
            var data = GetOrLoadGameData(_directory!); var profile = TempleSpeechProfile.Create(_map!, data.Read);
            var modSources = GetTalkingHeadSources();
            var baseMessages = MessageTextFile.Read(data.Read($"text/{_objectText!.Language}/dialog/actemvil.msg"));
            var camMessages = modSources.TryReadMessageText(_objectText.Language, "actemvil.msg", out MessageTextFile? modMsg) && modMsg != null
                ? modMsg : baseMessages;
            var text = new TempleSpeechText(profile, baseMessages, _objectText.Language);
            ClearRouteHover(); GetTree().Root.GuiEmbedSubwindows = true;
            Guid worldToken = _campaign!.SessionToken;
            var dialog = new TempleSpeechWindow { Size = new(896, 668), Theme = _hud.GetChild<Control>(0).Theme };
            dialog.ConfigureMedia(modSources, _campaign.CurrentMap == 4);
            _speechWindow = dialog; _speechProfile = profile;
            int NextPercentile() => _cameronRollOverride != null ? _cameronRollOverride() : TrapRandom.Between(1, 100);
            _cameronSession = CameronDialogueSession.CreateForWorld(_campaign, camMessages, NextPercentile);
            bool Active() => _speechWindow == dialog && _campaign?.SessionToken == worldToken && _departureWindow == null;
            dialog.DepartureRequested = () => { if (_speechWindow == dialog && _campaign?.SessionToken == worldToken) OpenNpcDeparture(); };

            TempleSpeechState CurrentDraftState() => _speechState != null ? profile.Classify(_speechState.Capture()) : TempleSpeechState.Unsupported;

            void SyncHeadAndRehearsal(CameronNodeView? forcedView = null, bool playVoice = true)
            {
                if (_cameronSession == null) return;
                CameronNodeView nodeView = forcedView ?? _cameronSession.Current;
                var state = CurrentDraftState();
                bool qualified = _campaign!.Character.QualifiesForTempleSpeech;
                bool canSave = qualified && state == TempleSpeechState.Accepted;
                bool canApply = qualified && state == TempleSpeechState.Accepted && _campaign.TempleProgress == null;
                dialog.ShowConversationNode(nodeView, _cameronSession.History, _speechDraft, state,
                    canSave, canApply, canSave, File.Exists(SpeechCheckpointPath), playVoice);
            }

            void Refresh() => SyncHeadAndRehearsal(null, playVoice: false);

            void SyncRehearsalToHeadNode(int stepIndex)
            {
                if (_cameronSession == null) return;
                CameronNodeId target = stepIndex switch
                {
                    0 => CameronNodeId.Node001,
                    1 => CameronNodeId.Node002,
                    2 => CameronNodeId.Node003,
                    3 => CameronNodeId.Node014,
                    _ => CameronNodeId.Node015Pass
                };
                if (_cameronSession.CurrentNode != target)
                    _cameronSession.ForceNode(target);
            }

            void Restart()
            {
                if (!Active()) return;
                _speechDraft?.Cancel();
                if (_campaign!.Character.QualifiesForTempleSpeech)
                {
                    _speechState = profile.CreateInitial();
                    _speechDraft = TempleSpeechDraft.Begin(profile, _speechState, SpeechIntelligence, _campaign.Character.TempleSpeechTag);
                }
                else
                {
                    _speechState = null;
                    _speechDraft = null;
                }
                SyncHeadAndRehearsal(_cameronSession?.Current, playVoice: true);
            }
            dialog.RestartRequested = () =>
            {
                if (!Active()) return;
                _cameronSession = CameronDialogueSession.CreateForWorld(_campaign!, camMessages, NextPercentile);
                Restart();
            };

            bool CommitLiveAcceptedSpeech()
            {
                if (_campaign == null || !_campaign.Character.QualifiesForTempleSpeech) return false;
                var accepted = profile.CreateInitial();
                var draft = TempleSpeechDraft.Begin(profile, accepted, SpeechIntelligence, _campaign.Character.TempleSpeechTag);
                if (draft == null) return false;
                while (!draft.ChoicesComplete)
                {
                    if (draft.Choose(profile.Step(draft.StepIndex).ChoiceOffset) != TempleSpeechStatus.Ready) return false;
                }
                if (draft.CommitDetached() != TempleSpeechStatus.Ready) return false;

                var departureProfile = TempleNpcDepartureProfile.Create(_map!, data.Read);
                var proposal = _campaign.PrepareTempleSpeech(departureProfile, accepted.Capture(), _walker?.Moving == true, SpeechIntelligence, _campaign.Character.TempleSpeechTag);
                if (proposal.Status != TempleWorldStatus.Ready || _campaign.CommitTempleSpeech(proposal.Plan, _walker?.Moving == true) != TempleWorldStatus.Ready)
                    return false;
                return true;
            }

            dialog.LiveOptionRequested = index =>
            {
                if (!Active() || _cameronSession == null) return;
                if (SpeechBlockedReason() != null) { dialog.Message("A sessão mudou. Feche e fale com Cameron novamente."); return; }

                CameronNodeView view = _cameronSession.ChooseOption(index);
                _campaign!.SetCameronDialogue(_cameronSession.State);

                switch (view.Outcome)
                {
                    case CameronOutcome.ClosePrepared:
                        CloseSpeechConsultation();
                        NavigationStatus("Cameron aguarda você ficar pronto (fale novamente quando estiver pronto). · K para salvar");
                        return;
                    case CameronOutcome.StartDuel:
                        CloseSpeechConsultation();
                        StartTempleDuel();
                        return;
                    case CameronOutcome.AcceptSpeech:
                        try
                        {
                            if (!CommitLiveAcceptedSpeech())
                            { dialog.Notice("A situação mudou. Feche e tente novamente."); return; }
                            CloseSpeechConsultation(); RefreshActiveTempleProjection();
                            SetTemplePlayback(true);
                            NavigationStatus("Cameron cedeu passagem pelo Templo. · K para salvar");
                        }
                        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                        { dialog.Notice("Os dados locais não estão disponíveis para concluir o Speech."); GD.Print("SPEECH_APPLY_UNAVAILABLE: " + error.Message); }
                        return;
                    case CameronOutcome.CloseArroyo:
                        CloseSpeechConsultation();
                        return;
                }

                // Keep rehearsal drawer aligned if user clicks the Speech persuasion route manually.
                if (_speechDraft != null && !_speechDraft.ChoicesComplete)
                {
                    int expectedNode = _speechDraft.StepIndex switch
                    {
                        0 => (int)CameronNodeId.Node002,
                        1 => (int)CameronNodeId.Node003,
                        2 => (int)CameronNodeId.Node014,
                        3 => (int)CameronNodeId.Node015Pass,
                        _ => -1
                    };
                    if ((int)view.NodeId == expectedNode)
                    {
                        _speechDraft.Choose(profile.Step(_speechDraft.StepIndex).ChoiceOffset);
                        if (_speechDraft.ChoicesComplete) _speechDraft.CommitDetached();
                    }
                }

                SyncHeadAndRehearsal(view, playVoice: true);
            };

            dialog.ApplyRequested = () =>
            {
                if (!Active() || _speechState == null || SpeechBlockedReason() != null) return;
                try
                {
                    var departureProfile = TempleNpcDepartureProfile.Create(_map!, data.Read);
                    var proposal = _campaign!.PrepareTempleSpeech(departureProfile, _speechState.Capture(), _walker?.Moving == true, SpeechIntelligence, _campaign.Character.TempleSpeechTag);
                    if (proposal.Status != TempleWorldStatus.Ready || _campaign.CommitTempleSpeech(proposal.Plan, _walker?.Moving == true) != TempleWorldStatus.Ready)
                    { dialog.Notice("A situação mudou. Feche e consulte novamente antes de aplicar a conversa."); return; }
                    CloseSpeechConsultation(); RefreshActiveTempleProjection();
                    NavigationStatus("Speech aceito na partida · saída manual disponível · K para salvar");
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                { dialog.Notice("Os dados locais não estão disponíveis para aplicar a conversa. O resultado do ensaio foi preservado."); GD.Print("SPEECH_APPLY_UNAVAILABLE: " + error.Message); }
            };
            dialog.ChooseRequested = () =>
            {
                if (!Active() || _speechDraft == null || _speechState == null) return;
                if (_speechDraft.ChoicesComplete) return;
                if (SpeechBlockedReason() != null) { dialog.Message("A sessão mudou. Feche e abra o ensaio novamente."); return; }
                var result = _speechDraft.Choose(profile.Step(_speechDraft.StepIndex).ChoiceOffset);
                if (result == TempleSpeechStatus.Ready && _speechDraft.ChoicesComplete) result = _speechDraft.CommitDetached();
                if (result != TempleSpeechStatus.Ready) { dialog.Message("Ensaio desatualizado. Feche e abra novamente."); return; }
                SyncRehearsalToHeadNode(_speechDraft.StepIndex);
                SyncHeadAndRehearsal(_cameronSession?.Current, playVoice: true);
            };
            dialog.SaveRequested = () =>
            {
                if (!Active() || _speechState == null
                    || profile.Classify(_speechState.Capture()) != TempleSpeechState.Accepted) return;
                try
                {
                    TempleSpeechStateFile.Write(SpeechCheckpointPath, profile, _speechState);
                    Refresh(); dialog.Notice("Resultado do ensaio salvo em arquivo separado. O checkpoint da partida não foi alterado.");
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                { dialog.Notice("Não foi possível salvar o ensaio. O arquivo anterior e a partida foram preservados."); GD.Print("SPEECH_SAVE_FAILED: " + error.Message); }
            };
            dialog.LoadRequested = () =>
            {
                if (!Active()) return;
                try
                {
                    var candidate = TempleSpeechStateFile.Read(SpeechCheckpointPath, profile);
                    _speechDraft?.Cancel(); _speechState = candidate;
                    _speechDraft = TempleSpeechDraft.Begin(profile, candidate, SpeechIntelligence, _campaign!.Character.TempleSpeechTag);
                    if (_speechDraft != null) SyncRehearsalToHeadNode(_speechDraft.StepIndex);
                    SyncHeadAndRehearsal(_cameronSession?.Current, playVoice: false);
                    dialog.Notice("Ensaio carregado. As escolhas anteriores foram substituídas; a partida permanece no mesmo estado.");
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                { dialog.Notice("Arquivo de ensaio indisponível ou incompatível. As escolhas atuais e a partida foram preservadas."); GD.Print("SPEECH_LOAD_REJECTED: " + error.Message); }
            };
            void Close() { if (_speechWindow == dialog) CloseSpeechConsultation(); }
            dialog.Confirmed += Close; dialog.Canceled += Close; dialog.CloseRequested += Close;
            _hud.AddChild(dialog); dialog.Inspect(profile, text); Restart();
            dialog.PopupCenteredClamped(new Vector2I(896, 668), .95f); RefreshSpeechAction();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            CloseSpeechConsultation(); NavigationStatus("Conversa indisponível: os dados locais não correspondem ao perfil verificado.");
            GD.Print("SPEECH_CONSULTATION_UNAVAILABLE: " + error.Message);
        }
    }
}
