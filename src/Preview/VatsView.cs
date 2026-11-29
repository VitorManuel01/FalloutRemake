using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// VATS 3D overlay (presentation of CE calledShotSelectHitLocation): the scene behind it is tinted green, and each of
/// the eight locations the rules allow floats beside its own part of the target's 3D body with the name the original
/// gives that creature (combat.msg) and the odds and AP of <see cref="CombatSession.Preview"/>. Choosing a location
/// attacks it through the same proposal the old window used; cancelling attacks nothing.
/// </summary>
public partial class VatsView : CanvasLayer
{
    private const string TintShader = """
        shader_type canvas_item;
        uniform sampler2D screen : hint_screen_texture, filter_linear_mipmap;
        uniform float strength : hint_range(0.0, 1.0) = 1.0;
        void fragment() {
            vec3 c = texture(screen, SCREEN_UV).rgb;
            float l = dot(c, vec3(0.299, 0.587, 0.114));
            vec3 green = vec3(l * 0.42, l * 1.08, l * 0.5) + vec3(0.0, 0.025, 0.01);
            vec2 d = SCREEN_UV - vec2(0.5);
            float vignette = 1.0 - dot(d, d) * 1.4;
            float scan = 0.96 + 0.04 * sin(SCREEN_UV.y * 900.0);
            COLOR = vec4(mix(c, green, strength * 0.88) * mix(1.0, vignette * scan, strength), 1.0);
        }
        """;

    private static readonly Color Bright = new("9dff7a"), Mid = new("5fd44a"), Dim = new("2f7a29"), Grey = new("6d7a6e"), Panel = new("061208d8");
    private readonly Dictionary<HitLocation, Button> _buttons = new();
    private readonly Dictionary<HitLocation, (string Name, int Chance, int Cost, bool Ready, string Detail)> _info = new();
    private readonly ColorRect _tint = new() { Name = "VatsTint", MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ColorRect _flash = new() { Name = "VatsFlash", MouseFilter = Control.MouseFilterEnum.Ignore, Color = new Color(0.6f, 1f, 0.55f, 0f) };
    private readonly Control _root = new() { Name = "VatsRoot", MouseFilter = Control.MouseFilterEnum.Stop };
    private readonly VatsLeaderLines _lines = new() { Name = "VatsLeaderLines", MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _title = new() { Name = "VatsTitle" }, _summary = new() { Name = "VatsSummary" }, _breakdown = new() { Name = "VatsBreakdown" },
        _hint = new() { Name = "VatsHint" }, _ap = new() { Name = "VatsActionPoints" }, _targetName = new() { Name = "VatsTargetName" };
    private readonly Button _prevTarget = new() { Name = "VatsPrevTarget", Text = "◀", FocusMode = Control.FocusModeEnum.None },
        _nextTarget = new() { Name = "VatsNextTarget", Text = "▶", FocusMode = Control.FocusModeEnum.None };
    private readonly HBoxContainer _targetBar = new() { Name = "VatsTargetBar" };
    private readonly PanelContainer _queuePanel = new() { Name = "VatsQueuePanel" };
    private readonly Label _queueList = new() { Name = "VatsQueueList" }, _notice = new() { Name = "VatsNotice" };
    private readonly Button _execute = new() { Name = "VatsExecute", Text = "Executar  ·  Espaço", FocusMode = Control.FocusModeEnum.None };
    private readonly Button _undo = new() { Name = "VatsUndo", Text = "Desfazer  ·  Backspace", FocusMode = Control.FocusModeEnum.None },
        _exit = new() { Name = "VatsExit", Text = "Sair  ·  Esc", FocusMode = Control.FocusModeEnum.None };
    private readonly Dictionary<HitLocation, int> _queuedHere = new();
    /// <summary>Labels are placed once the camera has settled, then stay put (layout on reveal, resize or a text change only).</summary>
    private bool _revealed;
    private Vector2 _laidOutFor;
    private readonly Dictionary<HitLocation, string> _odds = new();
    private int _queuedCount;
    private readonly PanelContainer _detailPanel = new() { Name = "VatsDetailPanel" };
    private ShaderMaterial? _tintMaterial;

    public Action<HitLocation>? Chosen, Focused;
    public Action? Cancelled;
    public Action<double>? Tick;
    /// <summary>Switch to the previous (−1) or next (+1) target of the fight without leaving VATS.</summary>
    public Action<int>? TargetStep;
    /// <summary>Run the queued shots (Space/Enter/F or the button); with nothing queued, the part in focus is queued first.</summary>
    public Action? ExecuteRequested;
    /// <summary>Drop the last queued shot (Backspace).</summary>
    public Action? UnqueueRequested;
    /// <summary>Where a location's part is on screen this frame (null when it is behind the camera).</summary>
    public Func<HitLocation, Vector2?>? ScreenAnchor;
    /// <summary>The target's centre on screen, which splits the labels into a left and a right column.</summary>
    public Func<Vector2?>? TargetCenter;
    /// <summary>Half the target's width on screen, so the label columns clear its body.</summary>
    public Func<float>? TargetHalfWidth;

    public HitLocation? HighlightedLocation { get; private set; }
    public string SummaryText => _summary.Text;
    public string BreakdownText => _breakdown.Text;
    public string TargetText => _targetName.Text;
    public Button PrevTargetButton => _prevTarget;
    public Button NextTargetButton => _nextTarget;
    public Button ExecuteButton => _execute;
    public Button UndoButton => _undo;
    public Button ExitButton => _exit;
    public bool Revealed => _revealed;
    public Vector2 LabelPosition(HitLocation location) => _buttons[location].Position;
    public string QueueText => _queueList.Text;
    public string NoticeText => _notice.Text;
    public int QueuedCount => _queuedCount;
    public Button ButtonFor(HitLocation location) => _buttons[location];
    public string LocationLabel(HitLocation location) => _info.TryGetValue(location, out var info) ? info.Name : VatsAnatomy.GenericName(location);
    public bool LocationReady(HitLocation location) => _info.TryGetValue(location, out var info) && info.Ready;

    public static string CriticalLocationHint(HitLocation location) => location switch
    {
        HitLocation.Eyes => "Maior bônus de crítico; pode cegar (−PE) ou causar nocaute severo.",
        HitLocation.Head => "Alto risco de nocaute ou inconsciência imediata em acertos críticos.",
        HitLocation.RightArm or HitLocation.LeftArm => "Pode incapacitar o membro e impedir o uso de armas.",
        HitLocation.RightLeg or HitLocation.LeftLeg => "Pode aleijar o membro, derrubar ou reduzir o movimento.",
        HitLocation.Groin => "Chance elevada de derrubada e perda de turno em críticos.",
        _ => "Alvo mais amplo e seguro; chance sólida com críticos de dano padrão."
    };

    public VatsView()
    {
        Layer = 60;
        foreach (HitLocation location in VatsAnatomy.Locations)
        {
            var button = new Button
            {
                Name = "Vats" + location, Flat = false, FocusMode = Control.FocusModeEnum.All, Disabled = true,
                CustomMinimumSize = new Vector2(150, 44), Alignment = HorizontalAlignment.Center
            };
            HitLocation loc = location;
            button.Pressed += () => { if (!button.Disabled) Chosen?.Invoke(loc); };
            button.MouseEntered += () => Focus(loc);
            button.FocusEntered += () => Focus(loc);
            _buttons[location] = button;
        }
    }

    public override void _Ready()
    {
        _tint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _tintMaterial = new ShaderMaterial { Shader = new Shader { Code = TintShader } };
        _tint.Material = _tintMaterial; AddChild(_tint);
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(_root);
        _lines.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _root.AddChild(_lines);
        foreach (Button button in _buttons.Values) { Style(button); _root.AddChild(button); }

        _title.Text = "V.A.T.S."; _title.Position = new Vector2(28, 20);
        _title.AddThemeFontSizeOverride("font_size", 30); _title.AddThemeColorOverride("font_color", Bright); _root.AddChild(_title);
        _summary.Position = new Vector2(30, 60); _summary.AddThemeFontSizeOverride("font_size", 15); _summary.AddThemeColorOverride("font_color", Mid); _root.AddChild(_summary);
        _ap.AddThemeFontSizeOverride("font_size", 22); _ap.AddThemeColorOverride("font_color", Bright); _root.AddChild(_ap);

        var panelStyle = new StyleBoxFlat { BgColor = Panel, BorderColor = Dim, ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 10, ContentMarginBottom = 10 };
        panelStyle.SetBorderWidthAll(2); panelStyle.SetCornerRadiusAll(3);
        _detailPanel.AddThemeStyleboxOverride("panel", panelStyle);
        _breakdown.AutowrapMode = TextServer.AutowrapMode.WordSmart; _breakdown.CustomMinimumSize = new Vector2(520, 0);
        _breakdown.AddThemeFontSizeOverride("font_size", 14); _breakdown.AddThemeColorOverride("font_color", new Color("b8f09c"));
        _detailPanel.AddChild(_breakdown); _root.AddChild(_detailPanel);
        _hint.Text = "Clique na parte: enfileirar · Espaço/Enter: executar · Backspace: desfazer · ↑/↓ W/S: parte · ←/→ A/D Tab: alvo · Esc: sair";
        _targetBar.AddThemeConstantOverride("separation", 14);
        foreach (Button arrow in new[] { _prevTarget, _nextTarget })
        {
            Style(arrow); arrow.CustomMinimumSize = new Vector2(44, 40); arrow.AddThemeFontSizeOverride("font_size", 18);
        }
        _prevTarget.Pressed += () => TargetStep?.Invoke(-1);
        _nextTarget.Pressed += () => TargetStep?.Invoke(1);
        _targetName.AddThemeFontSizeOverride("font_size", 20); _targetName.AddThemeColorOverride("font_color", Bright);
        _targetName.HorizontalAlignment = HorizontalAlignment.Center; _targetName.CustomMinimumSize = new Vector2(260, 0);
        _targetName.VerticalAlignment = VerticalAlignment.Center;
        _targetBar.AddChild(_prevTarget); _targetBar.AddChild(_targetName); _targetBar.AddChild(_nextTarget);
        _root.AddChild(_targetBar);

        var queueStyle = new StyleBoxFlat { BgColor = Panel, BorderColor = Dim, ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8 };
        queueStyle.SetBorderWidthAll(2); queueStyle.SetCornerRadiusAll(3);
        _queuePanel.AddThemeStyleboxOverride("panel", queueStyle);
        var queueBox = new VBoxContainer(); queueBox.AddThemeConstantOverride("separation", 6); _queuePanel.AddChild(queueBox);
        var queueTitle = new Label { Text = "Fila de tiros" }; queueTitle.AddThemeFontSizeOverride("font_size", 14); queueTitle.AddThemeColorOverride("font_color", Bright);
        _queueList.AddThemeFontSizeOverride("font_size", 13); _queueList.AddThemeColorOverride("font_color", new Color("b8f09c"));
        _queueList.CustomMinimumSize = new Vector2(260, 0); _queueList.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Style(_execute); _execute.CustomMinimumSize = new Vector2(260, 38); _execute.Pressed += () => ExecuteRequested?.Invoke();
        foreach (Button b in new[] { _undo, _exit }) { Style(b); b.CustomMinimumSize = new Vector2(127, 34); b.AddThemeFontSizeOverride("font_size", 13); }
        _undo.Pressed += () => UnqueueRequested?.Invoke();
        _exit.Pressed += () => Cancel();
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 6); row.AddChild(_undo); row.AddChild(_exit);
        queueBox.AddChild(queueTitle); queueBox.AddChild(_queueList); queueBox.AddChild(_execute); queueBox.AddChild(row);
        _root.AddChild(_queuePanel);
        _notice.AddThemeFontSizeOverride("font_size", 14); _notice.AddThemeColorOverride("font_color", new Color("ffd36b"));
        _root.AddChild(_notice);
        SetQueue(Array.Empty<string>(), 0, 0, new Dictionary<HitLocation, int>());
        _hint.AddThemeFontSizeOverride("font_size", 13); _hint.AddThemeColorOverride("font_color", Mid); _root.AddChild(_hint);

        _flash.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(_flash);
        _root.GuiInput += OnRootInput;
    }

    private static void Style(Button button)
    {
        StyleBoxFlat Box(Color bg, Color border, int width)
        {
            var box = new StyleBoxFlat { BgColor = bg, BorderColor = border, ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 4, ContentMarginBottom = 4 };
            box.SetBorderWidthAll(width); box.SetCornerRadiusAll(2); return box;
        }
        button.AddThemeStyleboxOverride("normal", Box(new Color("071a0bc8"), Dim, 1));
        button.AddThemeStyleboxOverride("hover", Box(new Color("12401bdd"), Bright, 2));
        button.AddThemeStyleboxOverride("focus", Box(new Color("12401bdd"), Bright, 2));
        button.AddThemeStyleboxOverride("pressed", Box(new Color("2a7a2ae6"), Bright, 2));
        button.AddThemeStyleboxOverride("disabled", Box(new Color("0a0f0ba0"), new Color("2b352c"), 1));
        button.AddThemeFontSizeOverride("font_size", 15);
        button.AddThemeColorOverride("font_color", Mid); button.AddThemeColorOverride("font_hover_color", Bright);
        button.AddThemeColorOverride("font_focus_color", Bright); button.AddThemeColorOverride("font_disabled_color", Grey);
    }

    /// <summary>Each location's creature-specific name and the fight's own odds and AP; a refused one stays disabled and says why.</summary>
    public void Refresh(string target, string blow, int actionPoints, Func<HitLocation, string> name,
        Func<HitLocation, CombatActionPreview> preview, Func<CombatActionStatus, string> refusal, int targetIndex = 0, int targetCount = 1, int? availableAp = null)
    {
        int left = availableAp ?? actionPoints;
        HitLocation? keep = HighlightedLocation;
        _summary.Text = $"{blow} → {target} · mirar custa 1 AP a mais";
        _targetName.Text = targetCount > 1 ? $"{target}  ·  {targetIndex + 1}/{targetCount}" : target;
        _prevTarget.Disabled = _nextTarget.Disabled = targetCount <= 1;
        _ap.Text = left == actionPoints ? $"AP {actionPoints}" : $"AP {actionPoints} → {left}";
        _info.Clear();
        HitLocation? initial = null;
        foreach (HitLocation location in VatsAnatomy.Locations)
        {
            CombatActionPreview result = preview(location);
            // The rules say Ready from the AP the player has now; the queue already spends some of it.
            bool affordable = result.ActionPointCost <= left;
            bool ready = result.Status == CombatActionStatus.Ready && affordable;
            int chance = result.ToHit?.Chance ?? 0;
            string label = name(location);
            string detail = result.ToHit is { } th && result.Damage is { } dm
                ? $"{label}: {th.Chance}% (perícia {th.Skill}% − AC {th.TargetArmorClass}{(th.DistanceModifier != 0 ? $" {th.DistanceModifier:+0;−0} dist." : "")}{(th.LocationPenalty > 0 ? $" − {th.LocationPenalty}% mira" : "")}{(th.CoverPenalty > 0 ? $" − {th.CoverPenalty}% cob." : "")}) · {result.ActionPointCost} AP · Dano {dm.MinDamage}–{dm.MaxDamage} (DT {dm.Threshold} / DR {dm.Resistance}%)\nEfeito crítico: {CriticalLocationHint(location)}"
                : $"{label}: {refusal(result.Status)}";
            if (result.Status == CombatActionStatus.Ready && !affordable) detail = $"{label}: sem AP para mais este tiro na fila ({result.ActionPointCost} AP, restam {left}).";
            _info[location] = (label, chance, result.ActionPointCost, ready, detail);
            Button button = _buttons[location];
            _odds[location] = result.ToHit != null ? $"{chance}%" : "—";
            button.Text = LabelText(location, label, _odds[location], result.ActionPointCost);
            button.Disabled = !ready; button.TooltipText = detail;
            if (initial == null && ready) initial = location;
        }
        // Switching targets keeps aiming at the same location when the new target allows it (FO4 keeps the part too).
        HitLocation focus = keep is { } k && _info[k].Ready ? k : initial ?? HitLocation.Torso;
        HighlightedLocation = null;
        Focus(focus);
        LayoutLabels();
    }

    private string LabelText(HitLocation location, string label, string odds, int cost) =>
        $"{label}{(_queuedHere.GetValueOrDefault(location) is > 0 and var n ? $"  ×{n}" : "")}\n{odds} · {cost} AP";

    /// <summary>The queued shots (in order), the AP they leave, and how many hit each part of the target on screen.</summary>
    public void SetQueue(IReadOnlyList<string> lines, int apLeft, int apSpent, IReadOnlyDictionary<HitLocation, int> queuedHere)
    {
        _queuedCount = lines.Count;
        _queuedHere.Clear(); foreach (var (loc, n) in queuedHere) _queuedHere[loc] = n;
        _queueList.Text = lines.Count == 0 ? "Vazia. Clique numa parte para enfileirar; Espaço ataca a parte em foco."
            : string.Join("\n", lines.Select((l, i) => $"{i + 1}. {l}")) + $"\nTotal {apSpent} AP · restam {apLeft}";
        _execute.Text = lines.Count == 0 ? "Atacar a parte em foco  ·  Espaço" : $"Executar {lines.Count} tiro(s)  ·  Espaço";
        foreach (var (loc, info) in _info) _buttons[loc].Text = LabelText(loc, info.Name, _odds.GetValueOrDefault(loc, "—"), info.Cost);
    }

    /// <summary>A short message about the queue (a refused shot, a dropped one).</summary>
    public void Notice(string text) => _notice.Text = text;

    private void Focus(HitLocation location)
    {
        if (HighlightedLocation == location && _breakdown.Text.Length > 0) return;
        HighlightedLocation = location;
        // The label in focus wears the focus style whether the mouse, the keyboard or a target switch put it there.
        if (_buttons[location] is { Disabled: false } b && b.IsInsideTree() && !b.HasFocus()) b.GrabFocus();
        if (_info.TryGetValue(location, out var info)) _breakdown.Text = info.Detail;
        Focused?.Invoke(location);
        _lines.QueueRedraw();
    }

    /// <summary>The green flash that hides the cut between the isometric and the VATS camera.</summary>
    public void Flash(float peak = 0.55f, float seconds = 0.32f)
    {
        _flash.Color = _flash.Color with { A = peak };
        CreateTween().TweenProperty(_flash, "color:a", 0f, seconds).SetEase(Tween.EaseType.Out);
    }

    public void Cancel() => Cancelled?.Invoke();

    public override void _Process(double delta)
    {
        if (!Visible) return;
        Tick?.Invoke(delta);
        LayoutPanels();
        Vector2 view = _root.Size.X > 0 ? _root.Size : GetViewport().GetVisibleRect().Size;
        if (_revealed && view != _laidOutFor) LayoutLabels();
    }

    /// <summary>The camera has settled: show the labels where the parts are now; they stay there.</summary>
    public void Reveal()
    {
        _revealed = true;
        LayoutLabels();
        SetLabelsVisible(true);
    }

    /// <summary>Hide the labels while the camera moves (a new target), so they never slide across the screen.</summary>
    public void Conceal()
    {
        _revealed = false;
        SetLabelsVisible(false);
    }

    private void SetLabelsVisible(bool visible)
    {
        foreach (Button b in _buttons.Values) b.Visible = visible;
        _lines.Visible = visible;
    }

    /// <summary>FO4-style placement: the labels stand in two columns either side of the target, each as level as it can be with its part.</summary>
    private void LayoutPanels()
    {
        Vector2 view = _root.Size.X > 0 ? _root.Size : GetViewport()?.GetVisibleRect().Size ?? new Vector2(1280, 720);
        _ap.Position = new Vector2(view.X - 140, 22);
        _targetBar.Size = _targetBar.GetCombinedMinimumSize();
        _targetBar.Position = new Vector2((view.X - _targetBar.Size.X) / 2, 18);
        _detailPanel.Position = new Vector2(28, view.Y - 150); _detailPanel.Size = new Vector2(Math.Min(620, view.X - 56), 0);
        _hint.Position = new Vector2(30, view.Y - 34);
        _queuePanel.Size = _queuePanel.GetCombinedMinimumSize();
        _queuePanel.Position = new Vector2(view.X - _queuePanel.Size.X - 28, view.Y - _queuePanel.Size.Y - 48);
        _notice.Position = new Vector2(30, view.Y - 180);
    }

    private void LayoutLabels()
    {
        LayoutPanels();
        if (!_revealed) return;
        Vector2 view = _root.Size.X > 0 ? _root.Size : GetViewport()?.GetVisibleRect().Size ?? new Vector2(1280, 720);
        _laidOutFor = view;
        Vector2 center = TargetCenter?.Invoke() ?? view / 2;
        var anchors = new Dictionary<HitLocation, Vector2>();
        foreach (HitLocation location in VatsAnatomy.Locations) anchors[location] = ScreenAnchor?.Invoke(location) ?? center;
        float gap = Math.Clamp((TargetHalfWidth?.Invoke() ?? view.X * 0.12f) + 48, 110, view.X * 0.36f);
        var placed = new List<(HitLocation Loc, Vector2 Anchor, Vector2 Pos, Vector2 Size)>();
        foreach (bool left in new[] { true, false })
        {
            var side = anchors.Where(a => (Math.Abs(a.Value.X - center.X) < 2 ? IsLeftByName(a.Key) : a.Value.X < center.X) == left)
                .OrderBy(a => a.Value.Y).ToList();
            float y = 90;
            foreach (var (loc, anchor) in side)
            {
                Button b = _buttons[loc]; Vector2 size = b.GetCombinedMinimumSize();
                float x = left ? Math.Max(16, center.X - gap - size.X) : Math.Min(view.X - size.X - 16, center.X + gap);
                float top = Math.Clamp(Math.Max(anchor.Y - size.Y / 2, y), 90, Math.Max(90, view.Y - 170 - size.Y));
                y = top + size.Y + 8;
                b.Position = new Vector2(x, top); b.Size = size;
                placed.Add((loc, anchor, b.Position, size));
            }
        }
        _lines.Set(placed.Select(p =>
        {
            bool leftSide = p.Pos.X + p.Size.X / 2 < center.X;
            Vector2 from = new(leftSide ? p.Pos.X + p.Size.X : p.Pos.X, p.Pos.Y + p.Size.Y / 2);
            return (p.Loc, from, p.Anchor, LocationReady(p.Loc));
        }).ToArray(), HighlightedLocation);
    }

    private static bool IsLeftByName(HitLocation location) => location is HitLocation.LeftArm or HitLocation.LeftLeg or HitLocation.Head;

    private void OnRootInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseMotion motion when NearestAnchor(motion.Position) is { } near: Focus(near); break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click when NearestAnchor(click.Position) is { } chosen && LocationReady(chosen):
                _root.AcceptEvent(); Chosen?.Invoke(chosen); break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }:
                _root.AcceptEvent(); Cancel(); break;
        }
    }

    private HitLocation? NearestAnchor(Vector2 position)
    {
        HitLocation? best = null; float bestDistance = 48 * 48;
        foreach (HitLocation location in VatsAnatomy.Locations)
            if (ScreenAnchor?.Invoke(location) is { } anchor && anchor.DistanceSquaredTo(position) < bestDistance) { bestDistance = anchor.DistanceSquaredTo(position); best = location; }
        return best;
    }

    public override void _Input(InputEvent @event)
    {
        if (!Visible || @event is not InputEventKey { Pressed: true } key) return;
        HitLocation[] order = VatsAnatomy.Locations;
        int index = Array.IndexOf(order, HighlightedLocation ?? HitLocation.Torso);
        switch (key.Keycode)
        {
            case Key.Escape: Cancel(); break;
            case Key.Up or Key.W: Step(-1); break;
            case Key.Down or Key.S: Step(1); break;
            case Key.Left or Key.A: TargetStep?.Invoke(-1); break;
            case Key.Right or Key.D: TargetStep?.Invoke(1); break;
            case Key.Tab: TargetStep?.Invoke(key.ShiftPressed ? -1 : 1); break;
            case Key.Enter or Key.KpEnter or Key.Space or Key.F: ExecuteRequested?.Invoke(); break;
            case Key.Backspace: UnqueueRequested?.Invoke(); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();

        void Step(int direction)
        {
            for (int i = 1; i <= order.Length; i++)
            {
                HitLocation next = order[((index + direction * i) % order.Length + order.Length) % order.Length];
                if (LocationReady(next)) { _buttons[next].GrabFocus(); Focus(next); return; }
            }
        }
    }
}

/// <summary>The thin lines from each VATS label to the dot on its body part.</summary>
public partial class VatsLeaderLines : Control
{
    private (HitLocation Loc, Vector2 From, Vector2 To, bool Ready)[] _lines = Array.Empty<(HitLocation, Vector2, Vector2, bool)>();
    private HitLocation? _highlighted;

    public void Set((HitLocation Loc, Vector2 From, Vector2 To, bool Ready)[] lines, HitLocation? highlighted)
    {
        _lines = lines; _highlighted = highlighted; QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var (loc, from, to, ready) in _lines)
        {
            bool hi = loc == _highlighted;
            Color color = !ready ? new Color("3b4a3ccc") : hi ? new Color("c8ff9a") : new Color("5fd44aaa");
            DrawLine(from, to, color, hi ? 2.2f : 1.2f, true);
            DrawCircle(to, hi ? 6 : 4, color);
            if (hi) DrawArc(to, 12, 0, Mathf.Tau, 24, color, 1.5f, true);
        }
    }
}

/// <summary>During a VATS playback, Space, Esc, Enter or a click skips the cinematic (the queued shots still run).</summary>
public partial class VatsCinematicInput : Node
{
    public Action? Skip;

    public override void _Input(InputEvent @event)
    {
        bool skip = @event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space or Key.Escape or Key.Enter or Key.KpEnter }
            || @event is InputEventMouseButton { Pressed: true };
        if (!skip) return;
        GetViewport().SetInputAsHandled();
        Skip?.Invoke();
    }
}
