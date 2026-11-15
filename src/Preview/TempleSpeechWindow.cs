using System;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TempleSpeechWindow : AcceptDialog
{
    private readonly Label _speaker = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart },
        _progress = new() { Name = "SpeechProgress", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly RichTextLabel _replies = new() { Name = "SpeechReplies", BbcodeEnabled = false,
        CustomMinimumSize = new(0, 140), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly Button _choice = new() { Name = "SpeechChoice", AutowrapMode = TextServer.AutowrapMode.WordSmart,
        CustomMinimumSize = new(0, 72), Alignment = HorizontalAlignment.Left },
        _restart = new() { Name = "SpeechRestart", Text = "Recomeçar ensaio" };
    private readonly Button _save = new() { Name = "SpeechSave", Text = "Salvar resultado", Disabled = true,
        TooltipText = "Salva somente o resultado do ensaio concluído, separado da partida." },
        _load = new() { Name = "SpeechLoad", Text = "Carregar ensaio", Disabled = true,
            TooltipText = "Substitui as escolhas deste ensaio pelo arquivo salvo. Não carrega a partida." };
    private readonly Label _status = new() { Name = "SpeechStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private TempleSpeechProfile? _profile;
    private TempleSpeechText? _text;
    private readonly Button _departure = new() { Name = "SpeechDeparture", Text = "Saída do NPC · ensaio", Visible = false };
    private readonly Button _apply = new() { Name = "SpeechApplyWorld", Text = "Aplicar à partida", Visible = false,
        TooltipText = "Aceita Speech com o perfil de teste e inicia a saída manual do NPC. K salva no checkpoint da partida." };
    public Action? ChooseRequested, RestartRequested, SaveRequested, LoadRequested, DepartureRequested, ApplyRequested;
    public string ReplyText => _replies.Text;
    public string ChoiceText => _choice.Text;
    public string StatusText => _status.Text;
    public bool ReadableLayout => _replies.GetGlobalRect().Size.X >= 280 && _replies.GetGlobalRect().Size.Y >= 130
        && _choice.GetGlobalRect().Size.X >= 280;
    public override void _Ready()
    {
        Title = "Conversa original · ensaio"; Exclusive = true; Transient = true; MinSize = new(560, 440);
        GetOkButton().Text = "Fechar ensaio";
        ClassicInterfaceSkin.Apply(this, "dialogue", new Rect2());
        var native = new ClassicNativeDialogCanvas(this, "dialogue", 148); AddChild(native);
        native.AddChild(_replies); native.AddChild(_choice);
        native.Place(_replies, new(146, 29, 354, 177), 14);
        native.Cover(new(136, 304, 380, 144));
        native.Place(_choice, new(144, 312, 364, 128), 14);
        native.MoveChild(_choice, native.GetChildCount() - 1);
        _choice.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _choice.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color("18251a") });
        var overlay = ClassicNativeDialogCanvas.Overlay(this, "SpeechAuditOverlay");
        var scroll = new ScrollContainer { Name = "SpeechAuditDrawer", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; overlay.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 5); scroll.AddChild(body);
        body.AddThemeFontSizeOverride("font_size", 12);
        body.AddChild(new Label { Text = "Ensaio separado da partida · INT 5 e Speech marcado. Somente cinco escolhas verificadas estão disponíveis. Nenhuma escolha concede XP, move o NPC ou muda seus itens e progresso.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color("e8c78d") });
        body.AddChild(_speaker); body.AddChild(_progress); body.AddChild(_status);
        var files = new HFlowContainer(); files.AddChild(_restart); files.AddChild(_save); files.AddChild(_load); files.AddChild(_departure); files.AddChild(_apply); body.AddChild(files);
        void Layout()
        {
            scroll.Position = new(16, Size.Y - 142); scroll.Size = new(Size.X - 32, 96); native.Fit();
        }
        SizeChanged += Layout; Layout();
        _choice.Pressed += () => { if (!_choice.Disabled) ChooseRequested?.Invoke(); };
        _restart.Pressed += () => RestartRequested?.Invoke();
        _save.Pressed += () => { if (!_save.Disabled) SaveRequested?.Invoke(); };
        _load.Pressed += () => { if (!_load.Disabled) LoadRequested?.Invoke(); };
        _departure.Pressed += () => { if (_departure.Visible && !_departure.Disabled) DepartureRequested?.Invoke(); };
        _apply.Pressed += () => { if (_apply.Visible && !_apply.Disabled) ApplyRequested?.Invoke(); };
    }
    public void Inspect(TempleSpeechProfile profile, TempleSpeechText text)
    { _profile = profile; _text = text; _speaker.Text = "Descrição original: " + text.Speaker; }
    public void Refresh(TempleSpeechDraft? draft, TempleSpeechState state)
    {
        bool done = state == TempleSpeechState.Accepted;
        _departure.Visible = done;
        _progress.Text = done ? "Ensaio concluído · estado da partida preservado" : $"Escolha {Math.Min(draft!.StepIndex + 1, 5)} de 5";
        _choice.Visible = !done; _choice.Disabled = done;
        if (done)
        {
            _replies.Text = "A alternativa de Speech foi aceita no ensaio separado. Aplicar à partida inicia a saída manual do NPC com esse resultado. O duelo ainda não está disponível.";
            _status.Text = "Você pode fechar ou recomeçar. O personagem permanece no mesmo lugar e os itens continuam com seus donos.";
            return;
        }
        var step = _profile!.Step(draft!.StepIndex);
        _replies.Text = _text!.Reply(step, "[nome do personagem]");
        _choice.Text = _text!.Message(step.ChoiceMessage);
        _status.Text = step.ReplyMessages.Length > 1 ? "O nome aparece como marcador porque o personagem deste protótipo ainda não tem nome definido." : "Escolha a resposta para continuar o ensaio.";
    }
    public void Message(string text) { _status.Text = text; _choice.Disabled = true; }
    public void PersistenceActions(bool canSave, bool canLoad) { _save.Disabled = !canSave; _load.Disabled = !canLoad; }
    public void Notice(string text) => _status.Text = text;
    public void ApplyAction(bool available) { _apply.Visible = available; _apply.Disabled = !available; }
}
