using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Independent presentation laboratory. Its editable fixture never creates or changes a WorldSession.</summary>
public partial class HudLab : Control
{
    private readonly ModularHud25D _hud = new();
    private readonly Dictionary<string, int> _commands = new();
    private SpinBox _hpInput = null!, _acInput = null!, _apInput = null!, _maxApInput = null!;
    private HSlider _scaleInput = null!;
    private CheckButton _combatInput = null!, _turnInput = null!, _expandedInput = null!, _boundsInput = null!;
    private OptionButton _attackInput = null!;
    private Label _state = null!;
    private int _hp = 36, _ac = 8, _ap = 10, _maxAp = 10, _attack;
    private bool _combat, _playerTurn = true, _rightHand, _expanded, _bounds, _test;
    private float _scale = 1;
    private string? _capture;
    private Vector2I _requestedResolution;
    private static readonly string[] Attacks = { "Soco", "Chute", "Lança · estocada", "Lança · arremesso" };
    private static readonly int[] Costs = { 3, 4, 4, 5 };

    public override async void _Ready()
    {
        try
        {
            if (DisplayServer.GetName() != "headless")
            {
                GetWindow().ContentScaleSize = Vector2I.Zero;
                GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            }
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            MouseFilter = MouseFilterEnum.Ignore;
            var background = new ColorRect { Color = new("111a1c"), MouseFilter = MouseFilterEnum.Ignore };
            background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); AddChild(background);
            BuildControls();
            var layer = new CanvasLayer { Layer = 1 }; AddChild(layer); layer.AddChild(_hud);
            ConnectCommands();
            string[] args = OS.GetCmdlineUserArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--hud-lab-test") _test = true;
                else if (args[i] == "--capture" && i + 1 < args.Length) _capture = args[++i];
                else if (args[i] == "--lab-resolution" && i + 1 < args.Length)
                {
                    string[] parts = args[++i].Split('x');
                    if (parts.Length != 2 || !int.TryParse(parts[0], out int width) || !int.TryParse(parts[1], out int height)
                        || width < 640 || height < 480 || width > 3840 || height > 2160)
                        throw new ArgumentException("Resolução inválida para o laboratório.");
                    _requestedResolution = new(width, height);
                }
                else throw new ArgumentException("Argumento desconhecido no laboratório: " + args[i]);
            }
            Refresh();
            _hud.AppendLog("lab", "Laboratório de apresentação. Dados de demonstração; nenhuma partida é alterada.");
            if (_test)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ApplyRequestedResolution();
                await CheckLaboratory();
                await Shutdown(0);
            }
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            if (_test) await Shutdown(1);
        }
    }

    private void BuildControls()
    {
        var panel = new PanelContainer { Position = new(24, 24), Size = new(780, 0) };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new("203032"), ContentMarginLeft = 20, ContentMarginRight = 20,
            ContentMarginTop = 16, ContentMarginBottom = 16,
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8
        });
        AddChild(panel);
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", 10); panel.AddChild(body);
        var heading = new Label { Text = "Laboratório da HUD · demonstração sem WorldSession" };
        heading.AddThemeFontSizeOverride("font_size", 21); body.AddChild(heading);
        body.AddChild(new Label { Text = "Controles abaixo alteram apenas esta fixture visual. Use a cena do Templo para testar a sessão real.",
            Modulate = new("a9c4bd"), AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(710, 0) });
        var stats = Row(body);
        _hpInput = Number(stats, "HP", -99, 999, _hp, value => { _hp = value; Refresh(); });
        _acInput = Number(stats, "AC", -99, 999, _ac, value => { _ac = value; Refresh(); });
        _apInput = Number(stats, "AP", 0, 20, _ap, value => { _ap = Math.Min(value, _maxAp); Refresh(); });
        _maxApInput = Number(stats, "AP máx.", 0, 20, _maxAp, value => { _maxAp = value; _ap = Math.Min(_ap, value); Refresh(); });
        AddButton(stats, "−1 AP", () => { _ap = Math.Max(0, _ap - 1); Refresh(); });
        AddButton(stats, "Recuperar AP", () => { _ap = _maxAp; Refresh(); });
        var mode = Row(body);
        mode.AddChild(new Label { Text = "Ataque" });
        _attackInput = new OptionButton { CustomMinimumSize = new(190, 0) };
        foreach (string attack in Attacks) _attackInput.AddItem(attack);
        _attackInput.ItemSelected += value => { _attack = (int)value; Refresh(); }; mode.AddChild(_attackInput);
        AddButton(mode, "Trocar mão", () => { _rightHand = !_rightHand; Refresh(); });
        _combatInput = Toggle(mode, "Combate", _combat, value => { _combat = value; Refresh(); });
        _turnInput = Toggle(mode, "Seu turno", _playerTurn, value => { _playerTurn = value; Refresh(); });
        var presentation = Row(body);
        presentation.AddChild(new Label { Text = "Escala" });
        _scaleInput = new HSlider { MinValue = .6, MaxValue = 1.5, Step = .05, Value = 1, CustomMinimumSize = new(160, 24) };
        _scaleInput.ValueChanged += value => { _scale = (float)value; Refresh(); }; presentation.AddChild(_scaleInput);
        _expandedInput = Toggle(presentation, "Cinto expandido", _expanded, value => { _expanded = value; Refresh(); });
        _boundsInput = Toggle(presentation, "Limites", _bounds, value => { _bounds = value; Refresh(); });
        var resolution = new OptionButton();
        foreach (string option in new[] { "Resolução da janela", "1280 × 720", "1920 × 1080", "2560 × 1440" }) resolution.AddItem(option);
        resolution.ItemSelected += index =>
        {
            if (index == 0) return;
            GetWindow().Size = index == 1 ? new(1280, 720) : index == 2 ? new(1920, 1080) : new(2560, 1440);
        };
        presentation.AddChild(resolution);
        var log = Row(body);
        var message = new LineEdit { PlaceholderText = "Mensagem de exploração, interação ou combate…", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        log.AddChild(message);
        void Send() { if (message.Text.Length > 0) { _hud.AppendLog("manual", message.Text, repeat: true); message.Clear(); } }
        message.TextSubmitted += _ => Send(); AddButton(log, "Inserir log", Send);
        _state = new Label { Modulate = new("d4c68b") }; body.AddChild(_state);
    }

    private static HBoxContainer Row(VBoxContainer body)
    { var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 10); body.AddChild(row); return row; }
    private static void AddButton(HBoxContainer row, string text, Action action)
    { var button = new Button { Text = text }; button.Pressed += () => action(); row.AddChild(button); }
    private static SpinBox Number(HBoxContainer row, string title, int min, int max, int initial, Action<int> action)
    {
        row.AddChild(new Label { Text = title });
        var number = new SpinBox { MinValue = min, MaxValue = max, Step = 1, Value = initial, CustomMinimumSize = new(88, 0) };
        number.ValueChanged += value => action((int)value); row.AddChild(number); return number;
    }
    private static CheckButton Toggle(HBoxContainer row, string title, bool initial, Action<bool> action)
    { var check = new CheckButton { Text = title, ButtonPressed = initial }; check.Toggled += value => action(value); row.AddChild(check); return check; }

    private void ConnectCommands()
    {
        void Record(string name) { _commands[name] = _commands.GetValueOrDefault(name) + 1; _hud.AppendLog("button", "Demonstração · " + name, repeat: true); }
        _hud.InventoryRequested = () => Record("INV");
        _hud.MenuRequested = () => Record("menu");
        _hud.MapRequested = () => Record("MAP");
        _hud.CharacterRequested = () => Record("CHA");
        _hud.PipRequested = () => Record("PIP");
        _hud.SkilldexRequested = () => Record("Skilldex");
        _hud.SwapHandRequested = () => { Record("mão"); _rightHand = !_rightHand; Refresh(); };
        _hud.AttackModeRequested = () => { Record("ataque"); _attack = (_attack + 1) % Attacks.Length; Refresh(); };
        _hud.EndTurnRequested = () => { Record("TURN"); _ap = _maxAp; Refresh(); };
        _hud.EndCombatRequested = () => { Record("CMBT"); _combat = false; Refresh(); };
    }
    private void Refresh()
    {
        if (!_hud.IsNodeReady()) return;
        _hpInput.SetValueNoSignal(_hp); _acInput.SetValueNoSignal(_ac); _apInput.SetValueNoSignal(_ap); _maxApInput.SetValueNoSignal(_maxAp);
        _scaleInput.SetValueNoSignal(_scale); _attackInput.Select(_attack);
        _combatInput.SetPressedNoSignal(_combat); _turnInput.SetPressedNoSignal(_playerTurn);
        _expandedInput.SetPressedNoSignal(_expanded); _boundsInput.SetPressedNoSignal(_bounds);
        _hud.SetPresentation(_scale, _expanded, _bounds);
        _hud.SetSession(_hp, _ac, _ap, _maxAp, Attacks[_attack], Costs[_attack], _rightHand ? "MÃO DIREITA · X" : "MÃO ESQUERDA · X", _combat, _playerTurn);
        _state.Text = $"Fixture visual · HP {_hp} · AC {_ac} · AP {_ap}/{_maxAp} · escala {_scale:0.00} · {(_expanded ? "cinto" : "compacta")}";
    }

    private async Task ApplyRequestedResolution()
    {
        if (DisplayServer.GetName() == "headless") return;
        if (_requestedResolution == Vector2I.Zero) return;
        GetWindow().Size = _requestedResolution;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"HUD_LAB_RESOLUTION: requested {_requestedResolution}, actual {GetViewportRect().Size}.");
        if (GetViewportRect().Size != (Vector2)_requestedResolution)
            throw new InvalidOperationException("The renderer did not retain the requested laboratory resolution.");
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (Node child in node.GetChildren()) { yield return child; foreach (Node nested in Descendants(child)) yield return nested; }
    }
    private static string SourcePath(Texture2D texture)
    {
        while (texture is AtlasTexture atlas) texture = atlas.Atlas;
        return texture.ResourcePath;
    }
    private static IEnumerable<Texture2D> Textures(Node node)
    {
        if (node is TextureRect rect && rect.Texture != null) yield return rect.Texture;
        if (node is TextureButton button)
        {
            if (button.TextureNormal != null) yield return button.TextureNormal;
            if (button.TexturePressed != null) yield return button.TexturePressed;
            if (button.TextureHover != null) yield return button.TextureHover;
        }
    }
    private async Task CheckLaboratory()
    {
        void Assert(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
        BaseButton Button(string name) => _hud.FindChild(name, true, false) as BaseButton ?? throw new InvalidDataException("Missing laboratory button: " + name);
        void Press(string name) { var button = Button(name); Assert(!button.Disabled, name + " unexpectedly disabled."); button.EmitSignal(BaseButton.SignalName.Pressed); }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var selected = Descendants(_hud).SelectMany(Textures).Select(SourcePath).ToArray();
        Assert(selected.Length >= 20 && selected.All(p => p.Contains("USE_THIS", StringComparison.Ordinal)), "A rendered sprite bypasses the selected USE_THIS assets.");
        Assert(Descendants(_hud).Count(n => n.Name.ToString().StartsWith("ActionPoint", StringComparison.Ordinal)) == 10, "Exactly ten AP indicators are required.");
        var hp = (HudDigitCounter)_hud.FindChild("HudHitPoints", true, false);
        var ac = (HudDigitCounter)_hud.FindChild("HudArmorClass", true, false);
        Assert(hp.Value == 36 && ac.Value == 8, "The sprite counters differ from their fixture values.");
        Assert(Descendants(hp).OfType<TextureRect>().Count() == 3 && Descendants(ac).OfType<TextureRect>().Count() == 3, "Counters need three independent digit sprites.");
        _ap = 3; Refresh(); Assert(_hud.LitActionPoints == 3, "Spending AP did not extinguish individual LEDs.");
        _maxAp = 7; _ap = 7; Refresh(); Assert(_hud.LitActionPoints == 7, "Refilling AP ignored the fixture maximum.");
        Rect2 bounds = _hud.ScreenRect;
        Assert(bounds.Position.X >= -1 && bounds.End.X <= GetViewportRect().Size.X + 1 && bounds.End.Y <= GetViewportRect().Size.Y + 1, "HUD extends beyond the viewport.");
        float defaultHeight = _hud.PanelHeight;
        Assert(defaultHeight < GetViewportRect().Size.Y * .23f, "Default HUD remains too tall for the playable area.");
        await Capture("compact");
        var inv = Button("HudInventory");
        Vector2 restPosition = inv.Position; Color restColor = inv.Modulate;
        inv.EmitSignal(BaseButton.SignalName.ButtonDown);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Assert(inv.Position != restPosition || inv.Modulate != restColor, "Mechanical button has no visual press feedback.");
        inv.EmitSignal(BaseButton.SignalName.ButtonUp);
        await ToSignal(GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
        Assert(inv.Position.DistanceTo(restPosition) < .1f && inv.Modulate.IsEqualApprox(restColor), "Button feedback failed to return to rest.");
        foreach (string name in new[] { "HudInventory", "HudMenu", "HudMap", "HudCharacter", "HudPip", "HudSkilldex", "HudSwapHand", "HudAttackMode" }) Press(name);
        Assert(new[] { "INV", "menu", "MAP", "CHA", "PIP", "Skilldex", "mão", "ataque" }.All(_commands.ContainsKey), "One or more HUD commands never reached the fixture.");
        async Task ClickAt(Vector2 point)
        {
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            GetViewport().PushInput(motion, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            using var down = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                ButtonMask = MouseButtonMask.Left, Pressed = true };
            GetViewport().PushInput(down, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            using var up = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = false };
            GetViewport().PushInput(up, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        foreach (var (name, command) in new[] { ("HudInventory", "INV"), ("HudMenu", "menu"), ("HudMap", "MAP"),
            ("HudCharacter", "CHA"), ("HudPip", "PIP"), ("HudSkilldexRed", "Skilldex"), ("HudAttackMode", "ataque"), ("HudSwapHand", "mão") })
        {
            int before = _commands.GetValueOrDefault(command);
            await ClickAt(Button(name).GetGlobalRect().GetCenter());
            Assert(_commands.GetValueOrDefault(command) == before + 1, "Viewport GUI click missed the visible button: " + name);
        }
        int totalCommands = _commands.Values.Sum();
        await ClickAt(new(GetViewportRect().Size.X - 24, 24));
        Assert(_commands.Values.Sum() == totalCommands, "A click outside the HUD activated a HUD command.");
        GD.Print("HUD_LAB_GUI_CLICK_OK: eight visible button centers route through viewport GUI input; outside clicks do not activate the HUD.");
        _scale = .6f; Refresh(); float smallHeight = _hud.PanelHeight;
        _scale = 1.5f; Refresh(); Assert(_hud.PanelHeight > smallHeight * 1.4f, "The centralized scale setting did not resize the HUD.");
        _scale = 1; Refresh();
        Vector2 invSize = inv.GetGlobalRect().Size;
        var log = (Control)_hud.FindChild("HudEventLog", true, false); float logWidth = log.GetGlobalRect().Size.X;
        _expanded = true; Refresh();
        Assert(log.GetGlobalRect().Size.X > logWidth, "Belt mode did not expand the log region.");
        Assert(inv.GetGlobalRect().Size.DistanceTo(invSize) < 1, "Belt mode stretched the buttons instead of the log/chassis seam.");
        await Capture("expanded");
        GD.Print("HUD_LAB_LAYOUT_OK: selected sprites, three-digit counters, exactly ten AP lenses, proportional scaling and local log expansion.");
        _expanded = false; _combat = true; Refresh();
        Assert(_hud.HatchOpen && !_hud.Hatch.AnimationComplete && _hud.Hatch.IndicatorState == "red", "Hatch did not begin opening with red indicators.");
        Assert(Button("HudEndTurn").Disabled && Button("HudEndCombat").Disabled, "Combat buttons are clickable through moving doors.");
        await ToSignal(GetTree().CreateTimer(.07), SceneTreeTimer.SignalName.Timeout);
        await Capture("transition");
        await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
        Assert(_hud.Hatch.AnimationComplete && _hud.Hatch.IndicatorState == "green", "Indicators turned green before the opening completed, or never turned green.");
        Rect2 hatchBounds = _hud.Hatch.GetGlobalRect();
        Assert(hatchBounds.Encloses(Button("HudEndTurn").GetGlobalRect()) && hatchBounds.Encloses(Button("HudEndCombat").GetGlobalRect()),
            "The inner combat buttons exceed the scaled hatch aperture.");
        await Capture("open");
        Press("HudEndTurn"); Assert(_ap == _maxAp && _commands.ContainsKey("TURN"), "TURN demo callback did not refill AP.");
        Press("HudEndCombat"); Assert(!_combat && _hud.Hatch.IndicatorState == "red", "CMBT did not begin the reverse closing transition.");
        await ToSignal(GetTree().CreateTimer(.65), SceneTreeTimer.SignalName.Timeout);
        Assert(_hud.Hatch.AnimationComplete && !_hud.HatchOpen && _hud.Hatch.IndicatorState == "off", "The closed hatch remained green or incomplete.");
        GD.Print("HUD_LAB_ANIMATION_OK: red opening/closing, green only at full opening, hidden buttons gated by door completion.");
        _hp = -12; _ac = -3; Refresh();
        Assert(hp.Value == -12 && ac.Value == -3 && hp.DisplayText.Contains('-') && ac.DisplayText.Contains('-'), "Negative fixture values broke the sprite counters.");
        await Capture("negative");
        _hp = 128; _ac = 42; _bounds = true; Refresh();
        _hud.AppendLog("qa", "Combate: você acertou o alvo.\nExploração: encontrou uma porta.\nInteração: inventário aberto.", repeat: true);
        await Capture("debug");
        GD.Print($"HUD_LAB_TEST_OK: independent presentation fixture at {GetViewportRect().Size}; no WorldSession or save data used.");
    }
    private async Task Capture(string suffix)
    {
        if (_capture == null || DisplayServer.GetName() == "headless") return;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = Path.ChangeExtension(_capture, suffix + ".png");
        using ViewportTexture texture = GetViewport().GetTexture(); using Image image = texture.GetImage();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (image.SavePng(path) != Error.Ok) throw new IOException("Unable to capture HUD laboratory: " + path);
        if (suffix == "compact" && image.SavePng(_capture) != Error.Ok) throw new IOException("Unable to save main laboratory capture.");
        GD.Print("HUD_LAB_CAPTURE_OK: " + path);
    }
    private async Task Shutdown(int code)
    {
        for (int i = GetChildCount() - 1; i >= 0; i--) GetChild(i).QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GC.Collect(); GC.WaitForPendingFinalizers();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Quit(code);
    }
}
