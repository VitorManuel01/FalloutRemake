using System;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Two approved door sprites retract independently over a clean, separate button panel.</summary>
public partial class MechanicalHudHatch : Control
{
    public static readonly Vector2 ReferenceSize = new(439, 432);
    public Vector2 RefSize => ReferenceSize;
    public Action? EndTurnRequested, EndCombatRequested;
    public float TransitionDurationScale { get; set; } = 1f;
    public bool IsOpen { get; private set; }
    public bool AnimationComplete { get; private set; } = true;
    public string IndicatorState { get; private set; } = "off";
    public event Action? StateChanged;

    private TextureRect _upper = null!, _lower = null!, _frame = null!;
    private MechanicalHudButton _turn = null!, _combat = null!;
    private Texture2D _offFrame = null!, _redFrame = null!, _greenFrame = null!;
    private Tween? _motion;
    private bool _playerTurn, _built;
    private readonly Vector2 _upperClosed = new(30, 30), _lowerClosed = new(30, -13);
    private static Texture2D Tex(string name) => GD.Load<Texture2D>("res://ui/hud25d/selected/hatch/" + name);

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Size = ReferenceSize;
        _offFrame = Tex("01_fechada_empty_meio_USE_THIS.png");
        _redFrame = Tex("02_inicio_abertura_luzes_vermelhas_empty_meio_USE_THIS.png");
        _greenFrame = Tex("08_aberta_ativa_estavel_empty_USE_THIS.png");
        // The octagonal aperture clips the transparent cutouts and stray pixels of the supplied lower door.
        // Only the aperture is the clipping mask: no replacement art or modified PNG is generated.
        var aperture = new Polygon2D
        {
            Name = "HatchAperture", Color = Colors.White,
            Polygon = new[] { new Vector2(25, 78), new(78, 26), new(360, 26), new(411, 78),
                new(411, 349), new(360, 402), new(78, 402), new(25, 349) },
            ClipChildren = ClipChildrenMode.Only
        };
        AddChild(aperture);
        Sprite(aperture, "InnerPanel", Tex("inner_buttons_empty_for_animation_USE_THIS.png"), new(27, 25), new(385, 385));
        _turn = Button(aperture, "HudEndTurn", "botão_turn_USE_THIS.png", new(113, 69), new(262, 142),
            "Encerrar turno · Espaço", () => EndTurnRequested?.Invoke());
        _combat = Button(aperture, "HudEndCombat", "botão_cmbt_USE_THIS.png", new(113, 212), new(262, 142),
            "Encerrar combate · Enter (quando permitido pelas regras de percepção)", () => EndCombatRequested?.Invoke());
        // Both leaves keep the same uniform source scale. Their different native canvases need different origins.
        Texture2D upper = Tex("door_upper_USE_THIS.png"), lower = Tex("door_lower_USE_THIS.png");
        _upper = Sprite(aperture, "UpperDoor", upper, _upperClosed, upper.GetSize() * 1.2f);
        _lower = Sprite(aperture, "LowerDoor", lower, _lowerClosed, lower.GetSize() * 1.2f);
        _frame = Sprite(this, "HatchFrame", _offFrame, Vector2.Zero, ReferenceSize);
        _built = true;
        UpdateButtons();
        if (IsOpen) Animate();
    }

    private static TextureRect Sprite(Node parent, string name, Texture2D texture, Vector2 position, Vector2 size)
    {
        var sprite = new TextureRect
        {
            Name = name, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = texture, Position = position, Size = size, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore
        };
        parent.AddChild(sprite); return sprite;
    }

    private MechanicalHudButton Button(Node parent, string name, string texture, Vector2 position, Vector2 size, string hint, Action action)
    {
        var button = new MechanicalHudButton
        {
            Name = name, IgnoreTextureSize = true, TextureNormal = Tex(texture), Position = position, Size = size,
            StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
            TooltipText = hint, MouseDefaultCursorShape = CursorShape.PointingHand, FocusMode = FocusModeEnum.None, Disabled = true
        };
        parent.AddChild(button);
        button.Pressed += () => { if (IsOpen && AnimationComplete && _playerTurn && !button.Disabled) action(); };
        return button;
    }

    public void SetCombat(bool combat, bool playerTurn)
    {
        bool changed = IsOpen != combat;
        IsOpen = combat; _playerTurn = playerTurn;
        if (!_built) return;
        if (changed) Animate();
        else UpdateButtons();
    }

    private void Animate()
    {
        _motion?.Kill(); AnimationComplete = false;
        IndicatorState = "red"; _frame.Texture = _redFrame;
        UpdateButtons(); StateChanged?.Invoke();
        Vector2 travel = new(227, 227);
        double scale = Math.Clamp(TransitionDurationScale, 0.25f, 2.0f);
        // The opposing diagonal leaves expose the fixed inner panel; the frame and its lights never move.
        _motion = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
        _motion.TweenProperty(_upper, "position", IsOpen ? _upperClosed - travel : _upperClosed, .42 * scale);
        _motion.TweenProperty(_lower, "position", IsOpen ? _lowerClosed + travel : _lowerClosed, .42 * scale);
        _motion.Chain().TweenInterval(.06 * scale);
        _motion.Chain().TweenCallback(Callable.From(() =>
        {
            AnimationComplete = true;
            IndicatorState = IsOpen ? "green" : "off";
            _frame.Texture = IsOpen ? _greenFrame : _offFrame;
            UpdateButtons(); StateChanged?.Invoke();
        }));
    }

    private void UpdateButtons()
    {
        bool disabled = !IsOpen || !AnimationComplete || !_playerTurn;
        foreach (MechanicalHudButton button in new[] { _turn, _combat })
        {
            button.Disabled = disabled;
            if (disabled) button.ReleaseFeedback();
            if (!button.MechanicallyPressed) button.Modulate = disabled ? new Color(.6f, .6f, .6f) : Colors.White;
        }
    }

    public override void _ExitTree() => _motion?.Kill();
}
