using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// CE calledShotSelectHitLocation: the eight locations in the original's two columns (_hit_loc_left: head, eyes, right
/// arm, right leg; _hit_loc_right: torso, groin, left arm, left leg), each with the hit chance _determine_to_hit gives
/// from where the player stands. Choosing one attacks it; closing the window attacks nothing.
/// </summary>
public partial class CalledShotWindow : AcceptDialog
{
    public static readonly HitLocation[] LeftColumn = { HitLocation.Head, HitLocation.Eyes, HitLocation.RightArm, HitLocation.RightLeg },
        RightColumn = { HitLocation.Torso, HitLocation.Groin, HitLocation.LeftArm, HitLocation.LeftLeg };
    private readonly Dictionary<HitLocation, Button> _buttons = new();
    private readonly Dictionary<HitLocation, (int Chance, bool Ready, string Breakdown)> _locationInfo = new();
    private readonly Label _summary = new() { Name = "CalledShotSummary", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(700, 0) };
    private readonly Label _breakdown = new() { Name = "CalledShotBreakdown", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(700, 46) };
    private readonly VatsBodyDiagram _diagram = new() { Name = "VatsBodyDiagram", CustomMinimumSize = new Vector2(180, 224) };
    public Action<HitLocation>? Chosen;
    public string SummaryText => _summary.Text;
    public string BreakdownText => _breakdown.Text;
    public HitLocation? HighlightedLocation => _diagram.HighlightedLocation;

    public static string LocationName(HitLocation location) => location switch
    {
        HitLocation.Head => "Cabeça", HitLocation.Eyes => "Olhos", HitLocation.RightArm => "Braço direito", HitLocation.RightLeg => "Perna direita",
        HitLocation.Torso => "Tronco", HitLocation.Groin => "Virilha", HitLocation.LeftArm => "Braço esquerdo", HitLocation.LeftLeg => "Perna esquerda",
        _ => "Sem mira"
    };

    public static string CriticalLocationHint(HitLocation location) => location switch
    {
        HitLocation.Eyes => "Maior bônus de crítico; pode cegar (−PE) ou causar nocaute severo.",
        HitLocation.Head => "Alto risco de nocaute ou inconsciência imediata em acertos críticos.",
        HitLocation.RightArm or HitLocation.LeftArm => "Pode incapacitar o braço e impedir uso de armas.",
        HitLocation.RightLeg or HitLocation.LeftLeg => "Pode aleijar a perna, derrubar ou reduzir movimento.",
        HitLocation.Groin => "Chance elevada de derrubada e perda de turno em críticos.",
        _ => "Alvo mais amplo e seguro; chance sólida com críticos de dano padrão."
    };

    public CalledShotWindow()
    {
        foreach (HitLocation location in LeftColumn) _buttons[location] = NewButton(location);
        foreach (HitLocation location in RightColumn) _buttons[location] = NewButton(location);
    }

    private Button NewButton(HitLocation location)
    {
        var button = new Button { Name = "CalledShot" + location, CustomMinimumSize = new Vector2(236, 38), Disabled = true };
        button.Pressed += () => { if (!button.Disabled) Chosen?.Invoke(location); };
        button.MouseEntered += () => FocusLocation(location);
        button.FocusEntered += () => FocusLocation(location);
        return button;
    }

    private void FocusLocation(HitLocation location)
    {
        _diagram.SetHighlightedLocation(location);
        if (_locationInfo.TryGetValue(location, out var info))
            _breakdown.Text = info.Breakdown;
    }

    public override void _Ready()
    {
        Title = "Mirar (VATS)"; Exclusive = true; Transient = true; MinSize = new Vector2I(740, 420); GetOkButton().Text = "Cancelar";
        var body = new VBoxContainer(); body.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(body);
        body.OffsetLeft = 20; body.OffsetRight = -20; body.OffsetTop = 14; body.OffsetBottom = -56; body.AddThemeConstantOverride("separation", 8);
        body.AddChild(_summary);
        var columns = new HBoxContainer(); columns.AddThemeConstantOverride("separation", 12); body.AddChild(columns);
        var leftList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; leftList.AddThemeConstantOverride("separation", 6); columns.AddChild(leftList);
        foreach (HitLocation location in LeftColumn) leftList.AddChild(_buttons[location]);
        columns.AddChild(_diagram);
        var rightList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; rightList.AddThemeConstantOverride("separation", 6); columns.AddChild(rightList);
        foreach (HitLocation location in RightColumn) rightList.AddChild(_buttons[location]);
        _diagram.LocationHovered = FocusLocation;
        _diagram.LocationClicked = location => { if (_buttons.TryGetValue(location, out var b) && !b.Disabled) Chosen?.Invoke(location); };
        _breakdown.AddThemeFontSizeOverride("font_size", 12);
        _breakdown.AddThemeColorOverride("font_color", new Color("b8f09c"));
        body.AddChild(_breakdown);
    }

    /// <summary>Each location's chance and AP from the fight's own preview; a refused one stays disabled and says why.</summary>
    public void Refresh(string target, string blow, Func<HitLocation, CombatActionPreview> preview, Func<CombatActionStatus, string> refusal)
    {
        _summary.Text = $"{blow} → {target}. Mirar custa 1 AP a mais; selecione a região desejada para comparar probabilidade, blindagem (DT/DR) e efeitos críticos.";
        _locationInfo.Clear();
        HitLocation? initial = null;
        foreach (var (location, button) in _buttons)
        {
            CombatActionPreview result = preview(location);
            bool ready = result.Status == CombatActionStatus.Ready;
            int chance = result.ToHit?.Chance ?? 0;
            button.Text = $"{LocationName(location)} · {(result.ToHit is { } hit ? $"{hit.Chance}%" : "—")} · {result.ActionPointCost} AP";
            button.Disabled = !ready;
            Color tint = !ready ? new Color("757d76") : chance >= 70 ? new Color("7df766") : chance >= 45 ? new Color("ffe169") : new Color("f47264");
            button.AddThemeColorOverride("font_color", tint);
            string detail = result.ToHit is { } th && result.Damage is { } dm
                ? $"{LocationName(location)}: {th.Chance}% (perícia {th.Skill}% − AC {th.TargetArmorClass}{(th.DistanceModifier != 0 ? $" {th.DistanceModifier:+0;−0} dist." : "")}{(th.LocationPenalty > 0 ? $" − {th.LocationPenalty}% mira" : "")}{(th.CoverPenalty > 0 ? $" − {th.CoverPenalty}% cob." : "")}) · Dano {dm.MinDamage}–{dm.MaxDamage} (DT {dm.Threshold} / DR {dm.Resistance}%)\nEfeito crítico: {CriticalLocationHint(location)}"
                : $"{LocationName(location)}: {refusal(result.Status)}";
            button.TooltipText = detail;
            _locationInfo[location] = (chance, ready, detail);
            if (initial == null && ready) initial = location;
        }
        _diagram.UpdateOdds(_locationInfo.ToDictionary(k => k.Key, v => (v.Value.Chance, v.Value.Ready)));
        FocusLocation(initial ?? HitLocation.Torso);
    }

    public Button ButtonFor(HitLocation location) => _buttons[location];
}

public partial class VatsBodyDiagram : Control
{
    private readonly Dictionary<HitLocation, (int Chance, bool Ready)> _odds = new();
    private static readonly (HitLocation Loc, Rect2 Zone)[] Zones =
    {
        (HitLocation.Eyes, new(72, 16, 36, 16)),
        (HitLocation.Head, new(66, 8, 48, 36)),
        (HitLocation.Torso, new(62, 48, 56, 68)),
        (HitLocation.RightArm, new(28, 50, 30, 68)),
        (HitLocation.LeftArm, new(122, 50, 30, 68)),
        (HitLocation.Groin, new(68, 118, 44, 24)),
        (HitLocation.RightLeg, new(54, 144, 34, 68)),
        (HitLocation.LeftLeg, new(92, 144, 34, 68))
    };
    public HitLocation? HighlightedLocation { get; private set; }
    public Action<HitLocation>? LocationHovered, LocationClicked;

    public override void _Ready() => MouseDefaultCursorShape = CursorShape.PointingHand;

    public void UpdateOdds(Dictionary<HitLocation, (int Chance, bool Ready)> odds)
    {
        _odds.Clear();
        foreach (var (loc, data) in odds) _odds[loc] = data;
        QueueRedraw();
    }

    public void SetHighlightedLocation(HitLocation location)
    {
        HighlightedLocation = location;
        QueueRedraw();
    }

    private HitLocation? LocationAt(Vector2 pos)
    {
        foreach (var (loc, rect) in Zones)
            if (rect.HasPoint(pos)) return loc;
        return null;
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion motion && LocationAt(motion.Position) is { } hover)
        {
            if (HighlightedLocation != hover) LocationHovered?.Invoke(hover);
        }
        else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click && LocationAt(click.Position) is { } chosen)
        {
            LocationClicked?.Invoke(chosen);
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("07120ae8"), true);
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("2f7a29"), false, 2);
        var outline = new Color("2e8f24");
        // Silhouette backdrop lines connecting limbs cleanly
        foreach (var (loc, zone) in Zones)
        {
            bool hi = HighlightedLocation == loc;
            var info = _odds.GetValueOrDefault(loc, (Chance: 0, Ready: false));
            Color fill = hi ? new Color("5cf54244") : info.Ready ? new Color("1a4a1888") : new Color("181d1877");
            Color border = hi ? new Color("ffe875") : !info.Ready ? new Color("475448")
                : info.Chance >= 70 ? new Color("66ee55") : info.Chance >= 45 ? new Color("e8cf58") : new Color("e05b4c");
            DrawRect(zone, fill, true);
            DrawRect(zone, border, false, hi ? 2.5f : 1.2f);
            if (loc != HitLocation.Eyes)
            {
                string pct = _odds.ContainsKey(loc) ? $"{info.Chance}%" : "";
                DrawString(ThemeDB.FallbackFont, zone.Position + new Vector2(4, zone.Size.Y * 0.5f + 4), pct,
                    HorizontalAlignment.Center, zone.Size.X - 8, 10, hi ? Colors.White : outline);
            }
        }
    }
}
