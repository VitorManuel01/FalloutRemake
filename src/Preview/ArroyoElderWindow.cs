using System;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class ArroyoElderWindow : AcceptDialog
{
    private readonly RichTextLabel _reply=new() {Name="ElderReply",BbcodeEnabled=false,CustomMinimumSize=new(0,130)};
    private readonly VBoxContainer _choices=new() {Name="ElderChoices"};
    private readonly Label _status=new() {Name="ElderStatus",AutowrapMode=TextServer.AutowrapMode.WordSmart};
    private readonly Button _restart=new() {Name="ElderRestart",Text="Recomeçar consulta"};
    private readonly Button _questMode=new() {Name="ElderQuestMode",Text="Ramos de missão (Node015/Node007)",
        TooltipText="Alterna entre o subconjunto pré-missão e os ramos auditados de missão e lembrete (Node015, Node007 e Node016)."};
    private readonly Button _commit=new() {Name="ElderCommitWorld",Text="Aplicar à partida",Visible=false,
        TooltipText="Registra o fim da primeira conversa com a anciã na sessão ativa (GVAR_TALKED_TO_ELDER = 1 e reação)."};
    public Action<int>? ChoiceRequested;
    public Action? RestartRequested;
    public Action? QuestModeToggleRequested;
    public Action? CommitElderDialogueRequested;
    private readonly Button _claimItems=new() {Name="ElderClaimItems",Text="Receber itens pendentes",Visible=false,
        TooltipText="Receber as 152 tampinhas e o cantil que esta partida antiga ainda não entregou."};
    public Action? ClaimItemsRequested;
    public void PendingItems(bool pending) => _claimItems.Visible=pending;
    public string ReplyText=>_reply.Text;
    public string StatusText=>_status.Text;
    public override void _Ready()
    {
        Title="Anciã · consulta original"; Exclusive=true; Transient=true; MinSize=new(580,440); GetOkButton().Text="Fechar consulta";
        ClassicInterfaceSkin.Apply(this,"dialogue",new Rect2());
        var native=new ClassicNativeDialogCanvas(this,"dialogue",148); AddChild(native);
        native.AddChild(_reply);
        native.Place(_reply,new(146,29,354,177),14);
        native.Cover(new(136,304,380,144));
        var choiceScroll=new ScrollContainer {Name="ElderChoicesScroll",Position=new(144,310),Size=new(364,132),HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
        native.AddChild(choiceScroll); choiceScroll.AddChild(_choices); _choices.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        _choices.AddThemeConstantOverride("separation",4);
        var overlay=ClassicNativeDialogCanvas.Overlay(this,"ElderAuditOverlay");
        var scroll=new ScrollContainer {Name="ElderAuditDrawer",HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled}; overlay.AddChild(scroll);
        var body=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill}; body.AddThemeConstantOverride("separation",5); scroll.AddChild(body);
        body.AddThemeFontSizeOverride("font_size",12);
        body.AddChild(new Label {Text="Consultar os textos não altera a partida. Use Aplicar à partida para confirmar o resultado ou Receber itens pendentes para retirar uma entrega antiga.",
            AutowrapMode=TextServer.AutowrapMode.WordSmart,Modulate=new Color("e8c78d")});
        body.AddChild(_status);
        var actions=new HFlowContainer(); actions.AddChild(_restart); actions.AddChild(_questMode); actions.AddChild(_commit); actions.AddChild(_claimItems); body.AddChild(actions);
        void Layout()
        {
            scroll.Position=new(16,Size.Y-142); scroll.Size=new(Size.X-32,96); native.Fit();
        }
        SizeChanged+=Layout; Layout();
        _restart.Pressed+=()=>RestartRequested?.Invoke();
        _questMode.Pressed+=()=>{if (!_questMode.Disabled) QuestModeToggleRequested?.Invoke();};
        _commit.Pressed+=()=>{if (_commit.Visible && !_commit.Disabled) CommitElderDialogueRequested?.Invoke();};
        _claimItems.Pressed+=()=>{if (_claimItems.Visible) ClaimItemsRequested?.Invoke();};
    }
    public void Refresh(ArroyoElderConsultation consultation,ArroyoElderText text,bool canCommit=false,bool committed=false,bool canToggleQuestMode=true)
    {
        foreach (Node child in _choices.GetChildren()) {_choices.RemoveChild(child); child.QueueFree();}
        var node=consultation.Current; _reply.Text=text.Message(node.Reply);
        foreach (var choice in node.Choices)
        {
            int offset=choice.Offset;
            var choose=ChoiceRequested;
            string tooltip=choice.Supported ? "Continuar a consulta"
                : offset==13814 ? "Indisponível: Área 11 ainda não conhecida no mapa-múndi (metarule(17, 11) == 0)."
                : offset is 13942 or 15794 or 17902 ? "Indisponível: Node009 lê/escreve local_var(10) fora do limite declarado (scripts.lst DeclaredLocals = 10)."
                : "Este trecho ainda não está disponível.";
            var button=new Button {Name="ElderChoice"+offset,Text=text.Message(choice.Message),Disabled=consultation.Complete || !choice.Supported,
                AutowrapMode=TextServer.AutowrapMode.WordSmart,Alignment=HorizontalAlignment.Left,CustomMinimumSize=new(0,48),
                TooltipText=tooltip};
            button.AddThemeFontSizeOverride("font_size",14);
            button.AddThemeStyleboxOverride("normal",new StyleBoxEmpty());
            button.AddThemeStyleboxOverride("hover",new StyleBoxFlat {BgColor=new Color("18251a")});
            _choices.AddChild(button); button.Pressed+=()=>{if (!button.Disabled) choose?.Invoke(offset);};
        }
        _questMode.Disabled=!canToggleQuestMode;
        _questMode.Text=consultation.QuestMode ? "Modo pré-missão" : "Ramos de missão (Node015/Node007)";
        _commit.Visible=canCommit; _commit.Disabled=!canCommit;
        _commit.TooltipText=consultation.QuestMode
            ? "Confirma o resultado da conversa. Ao aceitar a missão, recebe as tampinhas e o cantil uma única vez."
            : consultation.Repeat
                ? "Registra o resultado da conversa repetida (Node004) na sessão ativa e atualiza a reação da anciã."
                : "Registra o fim da primeira conversa com a anciã na sessão ativa (GVAR_TALKED_TO_ELDER = 1 e reação).";
        _status.Text=consultation.Complete ? canCommit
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
    public void Notice(string text)=>_status.Text=text;
}
