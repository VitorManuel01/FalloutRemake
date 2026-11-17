using System;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>A draft owns no item. Only the preview's revalidated commit can place one.</summary>
public partial class ExplosivePreparationWindow : ConfirmationDialog
{
    private readonly SpinBox _seconds = new() { Name = "ExplosiveSeconds", MinValue = ExplosiveTimer.MinimumSeconds,
        MaxValue = ExplosiveTimer.MaximumSeconds, Step = ExplosiveTimer.StepSeconds, Value = ExplosiveTimer.DefaultSeconds,
        Rounded = true, CustomMinimumSize = new(130, 0), Suffix = "s" };
    private readonly Label _status = new() { Name = "ExplosivePreparationStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private HudDigitCounter? _timerMinutes, _timerSeconds;
    private TextureButton? _doneButton;
    public Texture2D? Icon { get; set; }
    public Func<int, ExplosiveProposal>? Propose;
    public Func<ExplosiveProposalStatus, string>? Explain;
    public Action<ExplosiveUsePlan?>? SubmitRequested;
    public ExplosiveUsePlan? Plan { get; private set; }
    public int SelectedSeconds => (int)_seconds.Value;
    public string StatusText => _status.Text;
    public override void _Ready()
    {
        Title = "SET TIMER"; Exclusive = true; Transient = true; DialogHideOnOk = false; Borderless = true; TransparentBg = true;
        Size = new(518, 324); MinSize = new(518, 324);
        GetOkButton().Text = "Posicionar 1 unidade"; GetCancelButton().Text = "Cancelar";
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Visible = false };
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(scroll);
        scroll.OffsetLeft = 20; scroll.OffsetRight = -20; scroll.OffsetTop = 16; scroll.OffsetBottom = -60;
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 14); scroll.AddChild(body);
        body.AddChild(new Label { Text = "Uma unidade será deixada no chão, junto do personagem.", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        body.AddChild(new Label { Text = "Ensaio controlado: a preparação sempre tem sucesso. Depois, use Tempo · ensaio para avançar o prazo manualmente. Posicionar não provoca uma explosão.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color("e8c78d") });
        var row = new HBoxContainer(); row.AddChild(new Label { Text = "Temporizador (10–180 s):" }); row.AddChild(_seconds); body.AddChild(row);
        body.AddChild(_status);
        ConfigureSetTimerCanvas();
        _seconds.ValueChanged += _ => RefreshPlan();
        Confirmed += () => { _seconds.Apply(); if (!GetOkButton().Disabled) SubmitRequested?.Invoke(Plan); };
        RefreshPlan();
    }
    private void ConfigureSetTimerCanvas()
    {
        ClassicInterfaceSkin.Apply(this, "quantity", new Rect2());
        GetOkButton().Hide(); GetCancelButton().Hide();
        var canvas = new NativeInterfaceCanvas { Name = "ExplosiveTimerCanvas", Role = "quantity", AvailableRegion = () => new Rect2(Vector2.Zero, Size) };
        AddChild(canvas);
        // Cover the ALL button recess from movemult.frm with a clean metal plate patch so SET TIMER matches Fallout 2's layout.
        var bg = ClassicInterfaceAssets.Get("quantity");
        Vector2 ratio = bg.Texture.GetSize() / bg.NativeSize;
        var patch = new AtlasTexture { Atlas = bg.Texture, Region = new(new Vector2(118, 12) * ratio, new Vector2(98, 26) * ratio), FilterClip = true };
        canvas.AddChild(new TextureRect { Name = "SetTimerPlateCover", Texture = patch, Position = new(118, 78), Size = new(98, 38),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = Control.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore });
        canvas.Stencil("SetTimerTitle", "SET TIMER", new(0, 10, 259, 24));
        canvas.AddChild(new TextureRect { Name = "ExplosiveTimerIcon", Texture = Icon, Position = new(18, 45), Size = new(87, 61),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = Control.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore });
        // Opaque drum backing masks the baked "22223" tumbler artwork in movemult.frm so nothing bleeds behind M:SS.
        canvas.AddChild(new ColorRect { Name = "SetTimerDrumCover", Color = new Color("0b0b0b"),
            Position = new(123, 44), Size = new(74, 25), MouseFilter = Control.MouseFilterEnum.Ignore });
        _timerMinutes = new HudDigitCounter { Name = "TimerMinutes", DigitCount = 1, Position = new(126, 45), Size = new(18, 24) };
        _timerMinutes.SetGap(0); canvas.AddChild(_timerMinutes);
        var colon = canvas.Label("TimerColon", ":", new(144, 43, 12, 26), 15, new Color("e6e6e6"));
        colon.HorizontalAlignment = HorizontalAlignment.Center; colon.VerticalAlignment = VerticalAlignment.Center;
        _timerSeconds = new HudDigitCounter { Name = "TimerSeconds", DigitCount = 2, Position = new(156, 45), Size = new(39, 24) };
        _timerSeconds.SetGap(1); canvas.AddChild(_timerSeconds);
        TextureButton Button(string name, Rect2 rect, string normal, string pressed, Action action)
        {
            var button = new TextureButton { Name = name, Position = rect.Position, Size = rect.Size, IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + normal).Texture,
                TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + pressed).Texture,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand, TextureFilter = Control.TextureFilterEnum.Nearest };
            canvas.AddChild(button); button.Pressed += () => { if (!button.Disabled) action(); }; return button;
        }
        Button("TimerPlus", new(200, 46, 16, 12), "splsoff", "splson",
            () => _seconds.Value = Math.Min(ExplosiveTimer.MaximumSeconds, _seconds.Value + ExplosiveTimer.StepSeconds));
        Button("TimerMinus", new(200, 58, 17, 12), "snegoff", "snegon",
            () => _seconds.Value = Math.Max(ExplosiveTimer.MinimumSeconds, _seconds.Value - ExplosiveTimer.StepSeconds));
        canvas.Stencil("TimerDoneLabel", "DONE", new(26, 124, 70, 22));
        canvas.Stencil("TimerCancelLabel", "CANCEL", new(166, 124, 68, 22));
        _doneButton = Button("TimerDoneAction", new(98, 128, 15, 16), "lilredup", "lilreddn",
            () => GetOkButton().EmitSignal(BaseButton.SignalName.Pressed));
        Button("TimerCancelAction", new(148, 128, 15, 16), "lilredup", "lilreddn",
            () => GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed));
    }
    private void RefreshPlan()
    {
        int totalSeconds = (int)_seconds.Value;
        _seconds.GetLineEdit().Text = totalSeconds.ToString();
        _timerMinutes?.SetValue(Math.Clamp(totalSeconds / 60, 0, 9));
        _timerSeconds?.SetValue(Math.Clamp(totalSeconds % 60, 0, 59));
        ExplosiveProposal proposal = Propose?.Invoke(totalSeconds) ?? new(ExplosiveProposalStatus.Unavailable);
        Plan = proposal.Plan; GetOkButton().Disabled = proposal.Status != ExplosiveProposalStatus.Ready;
        if (_doneButton != null) _doneButton.Disabled = GetOkButton().Disabled;
        _status.Text = Plan != null ? $"Prazo escolhido: {Plan.Schedule.SelectedSeconds} s. Local dentro do alcance da barreira. Cancelar mantém o item na bolsa." : Explain?.Invoke(proposal.Status) ?? Hint(proposal.Status);
    }
    public void Reject(string hint)
    {
        Plan = null; _status.Text = hint; GetOkButton().Disabled = true;
        if (_doneButton != null) _doneButton.Disabled = true;
    }
    public static string Hint(ExplosiveProposalStatus status) => status switch
    {
        ExplosiveProposalStatus.Busy => "Termine ou pare a caminhada antes de posicionar.",
        ExplosiveProposalStatus.NoItem => "Esta unidade já não está disponível na bolsa.",
        ExplosiveProposalStatus.AtExit => "Saia da passagem antes de posicionar.",
        ExplosiveProposalStatus.InvalidTimer => "Escolha de 10 a 180 segundos, em passos de 10.",
        ExplosiveProposalStatus.Unsupported => "Este item ainda não tem preparação disponível.",
        _ => "Volte à elevação do personagem e escolha uma posição caminhável."
    };
}
