using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Backlog #20: Top combat initiative strip showing turn order portraits/icons, pulsing active contour,
/// status condition badges, click-to-focus camera, and predicted next-round turn order changes.
/// </summary>
public partial class CombatInitiativeBar : PanelContainer
{
    private readonly ResourceScope _resources = new();
    private readonly Dictionary<string, Texture2D> _creatureIcons = new(StringComparer.Ordinal);
    private readonly HBoxContainer _slotsRow = new();
    private readonly HBoxContainer _nextRoundRow = new();
    private readonly Label _roundLabel = new() { Name = "InitiativeRoundLabel" };
    private readonly Label _nextRoundChangedBadge = new() { Name = "NextRoundChangedBadge", Text = "ORDEM MUDA", Visible = false };
    private readonly List<string> _slotIds = new();
    private StyleBoxFlat _activeStyle = null!, _activeHoverStyle = null!,
        _playerStyle = null!, _playerHoverStyle = null!,
        _enemyStyle = null!, _enemyHoverStyle = null!;
    private bool _hasActiveSlot;
    public Action<string>? CombatantClicked;
    public float ActivePulsePhase { get; private set; }
    public bool NextRoundOrderChanged { get; private set; }
    public string[] PredictedNextRoundOrder { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> CurrentOrderIds => _slotIds;
    public int SlotCount => _slotIds.Count;

    public override void _Ready()
    {
        Name = "CombatInitiativeBar";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AnchorLeft = 0.5f;
        AnchorRight = 0.5f;
        AnchorTop = 0f;
        AnchorBottom = 0f;
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.End;
        OffsetTop = 12f;
        OffsetBottom = 12f;

        AddThemeStyleboxOverride("panel", _resources.Own(new StyleBoxFlat
        {
            BgColor = new Color("101715eb"),
            BorderColor = new Color("4d5f53"),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 8,
            CornerRadiusTopRight = 8,
            CornerRadiusBottomLeft = 8,
            CornerRadiusBottomRight = 8,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 6,
            ContentMarginBottom = 6
        }));

        var outer = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        outer.AddThemeConstantOverride("separation", 5);
        AddChild(outer);

        var headerRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        headerRow.AddThemeConstantOverride("separation", 8);
        outer.AddChild(headerRow);

        _roundLabel.AddThemeFontSizeOverride("font_size", 13);
        _roundLabel.AddThemeColorOverride("font_color", new Color("f0cf7b"));
        headerRow.AddChild(_roundLabel);

        _slotsRow.Name = "InitiativeSlotsRow";
        _slotsRow.AddThemeConstantOverride("separation", 6);
        headerRow.AddChild(_slotsRow);

        var nextRow = new HBoxContainer { Name = "InitiativeNextRoundBar", MouseFilter = MouseFilterEnum.Ignore };
        nextRow.AddThemeConstantOverride("separation", 6);
        outer.AddChild(nextRow);

        var nextPrefix = new Label { Text = "▶ Próx. rodada:" };
        nextPrefix.AddThemeFontSizeOverride("font_size", 11);
        nextPrefix.AddThemeColorOverride("font_color", new Color("96aca0"));
        nextRow.AddChild(nextPrefix);

        _nextRoundRow.AddThemeConstantOverride("separation", 4);
        nextRow.AddChild(_nextRoundRow);

        _nextRoundChangedBadge.AddThemeFontSizeOverride("font_size", 10);
        _nextRoundChangedBadge.AddThemeColorOverride("font_color", new Color("ffe082"));
        nextRow.AddChild(_nextRoundChangedBadge);

        (_activeStyle, _activeHoverStyle) = MakeSlotStyles("26341f", "ffe875", 3);
        (_playerStyle, _playerHoverStyle) = MakeSlotStyles("16201de8", "5fa85a", 1);
        (_enemyStyle, _enemyHoverStyle) = MakeSlotStyles("16201de8", "8a4d45", 1);
    }

    private (StyleBoxFlat Normal, StyleBoxFlat Hover) MakeSlotStyles(string bg, string border, int width)
    {
        var normal = _resources.Own(new StyleBoxFlat
        {
            BgColor = new Color(bg),
            BorderColor = new Color(border),
            BorderWidthLeft = width,
            BorderWidthTop = width,
            BorderWidthRight = width,
            BorderWidthBottom = width,
            CornerRadiusTopLeft = 5,
            CornerRadiusTopRight = 5,
            CornerRadiusBottomLeft = 5,
            CornerRadiusBottomRight = 5,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        });
        var hover = _resources.Own((StyleBoxFlat)normal.Duplicate());
        hover.BgColor = normal.BgColor.Lightened(0.15f);
        return (normal, hover);
    }

    public void SetTopOffset(float top)
    {
        OffsetTop = top;
        OffsetBottom = top;
    }

    public override void _Process(double delta)
    {
        if (!Visible || !_hasActiveSlot || _activeStyle == null) return;
        ActivePulsePhase = (ActivePulsePhase + (float)delta * 4.5f) % Mathf.Tau;
        float t = 0.5f + 0.5f * Mathf.Sin(ActivePulsePhase);
        _activeStyle.BorderColor = new Color("c48526").Lerp(new Color("ffe875"), t);
        _activeStyle.BgColor = new Color("222c1f").Lerp(new Color("334424"), t * 0.45f);
    }

    public void Refresh(CombatSession? combat, Func<string, string> resolveName, Texture2D? playerPortrait, Func<CombatantState, bool>? autonomousAlly = null)
    {
        ClearChildren(_slotsRow);
        ClearChildren(_nextRoundRow);
        _slotIds.Clear();
        _hasActiveSlot = false;

        if (combat == null || combat.Turn.Over)
        {
            Visible = false;
            NextRoundOrderChanged = false;
            PredictedNextRoundOrder = Array.Empty<string>();
            return;
        }

        Visible = true;
        _roundLabel.Text = $"RODADA {combat.Turn.Round}";

        string[] livingCurrentOrder = combat.Turn.Order
            .Where(id => combat.Combatants.FirstOrDefault(c => c.Id == id) is { Alive: true })
            .ToArray();
        string[] nextOrder = CombatInitiative.Order(combat.Combatants.Where(c => c.Alive), initiatorId: null);
        PredictedNextRoundOrder = nextOrder;
        NextRoundOrderChanged = !livingCurrentOrder.SequenceEqual(nextOrder, StringComparer.Ordinal);
        _nextRoundChangedBadge.Visible = NextRoundOrderChanged;

        foreach (string id in livingCurrentOrder)
        {
            CombatantState c = combat.Get(id);
            _slotIds.Add(id);
            bool active = combat.Turn.ActiveId == id;
            bool ally = c.PlayerControlled || autonomousAlly?.Invoke(c) == true;
            Button slot = BuildSlotCard(c, resolveName(id), playerPortrait, active, ally, combat.ReservedOverwatchActionPoints(c));
            _slotsRow.AddChild(slot);
        }

        for (int i = 0; i < nextOrder.Length; i++)
        {
            string id = nextOrder[i];
            CombatantState c = combat.Get(id);
            bool shifted = i >= livingCurrentOrder.Length || livingCurrentOrder[i] != id;
            var chip = new Label
            {
                Name = $"NextRoundSlot_{SanitizeName(id)}",
                Text = $"{i + 1}. {CompactName(resolveName(id))} (Seq {c.Stats.Sequence})"
            };
            chip.AddThemeFontSizeOverride("font_size", 11);
            chip.AddThemeColorOverride("font_color", shifted ? new Color("f7d97e") : new Color("b3c7ba"));
            _nextRoundRow.AddChild(chip);
        }
    }

    public Button? SlotButtonFor(string combatantId) =>
        _slotsRow.FindChild($"InitiativeSlot_{SanitizeName(combatantId)}", true, false) as Button;

    public Color ActivePulseBorderColor => _hasActiveSlot ? _activeStyle.BorderColor : Colors.Transparent;

    private Button BuildSlotCard(CombatantState combatant, string displayName, Texture2D? playerPortrait, bool active, bool ally, int? reservedAp)
    {
        var button = new Button
        {
            Name = $"InitiativeSlot_{SanitizeName(combatant.Id)}",
            CustomMinimumSize = new Vector2(138, 0),
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = $"Clique para centralizar a câmera em {displayName} · HP {combatant.HitPoints}/{combatant.Stats.MaxHitPoints} · SEQ {combatant.Stats.Sequence}"
        };

        var (normalStyle, hoverStyle) = active
            ? (_activeStyle, _activeHoverStyle)
            : ally ? (_playerStyle, _playerHoverStyle) : (_enemyStyle, _enemyHoverStyle);
        button.AddThemeStyleboxOverride("normal", normalStyle);
        button.AddThemeStyleboxOverride("hover", hoverStyle);
        button.AddThemeStyleboxOverride("pressed", hoverStyle);
        if (active) _hasActiveSlot = true;

        string clickedId = combatant.Id;
        button.Pressed += () => CombatantClicked?.Invoke(clickedId);

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 6);
        button.AddChild(row);

        Texture2D portraitTex = combatant.IsPlayer && playerPortrait != null
            ? playerPortrait
            : CreatureIconFor(combatant);
        var portrait = new TextureRect
        {
            Name = "Portrait",
            Texture = portraitTex,
            CustomMinimumSize = new Vector2(32, 32),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddChild(portrait);

        var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        info.AddThemeConstantOverride("separation", 1);
        row.AddChild(info);

        var nameLbl = new Label
        {
            Text = CompactName(displayName),
            ClipText = true,
            CustomMinimumSize = new Vector2(88, 0),
            MouseFilter = MouseFilterEnum.Ignore
        };
        nameLbl.AddThemeFontSizeOverride("font_size", 11);
        nameLbl.AddThemeColorOverride("font_color", active ? new Color("fff0a8") : ally ? new Color("9ff788") : new Color("f0b7ac"));
        info.AddChild(nameLbl);

        var hpLbl = new Label
        {
            Text = $"HP {combatant.HitPoints}/{combatant.Stats.MaxHitPoints} · {(active ? $"{combatant.ActionPoints} AP" : $"SEQ {combatant.Stats.Sequence}")}",
            MouseFilter = MouseFilterEnum.Ignore
        };
        hpLbl.AddThemeFontSizeOverride("font_size", 10);
        hpLbl.AddThemeColorOverride("font_color", new Color("cdd7d2"));
        info.AddChild(hpLbl);

        var badges = new HBoxContainer { Name = "ConditionBadges", MouseFilter = MouseFilterEnum.Ignore };
        badges.AddThemeConstantOverride("separation", 3);
        info.AddChild(badges);

        if (reservedAp is int ap)
        {
            string watch = $"Overwatch · {ap} AP reservados";
            AddConditionBadge(badges, "VIGIA", watch, new Color("bde67c"));
            button.TooltipText += $" · {watch}";
        }
        if (combatant.Poison.Active) AddConditionBadge(badges, "VEN", "Envenenado", new Color("48c758"));
        if (combatant.Conditions.HasFlag(DamageFlags.Blind)) AddConditionBadge(badges, "CEG", "Olhos danificados / Cego", new Color("e8b948"));
        if ((combatant.Conditions & (DamageFlags.CrippledArms | DamageFlags.CrippledLegs)) != 0) AddConditionBadge(badges, "ALE", "Membro aleijado", new Color("e07e3c"));
        if ((combatant.Conditions & (DamageFlags.KnockedDown | DamageFlags.KnockedOut)) != 0) AddConditionBadge(badges, "CAI", "Caído / Nocauteado", new Color("e04a4a"));

        return button;
    }

    private static void AddConditionBadge(HBoxContainer parent, string code, string hint, Color color)
    {
        var lbl = new Label
        {
            Name = "Condition_" + code,
            Text = code,
            TooltipText = hint,
            MouseFilter = MouseFilterEnum.Ignore
        };
        lbl.AddThemeFontSizeOverride("font_size", 9);
        lbl.AddThemeColorOverride("font_color", color);
        parent.AddChild(lbl);
    }

    private Texture2D CreatureIconFor(CombatantState combatant)
    {
        string kind = combatant.IsPlayer ? "player"
            : combatant.Pid == 0x0100017E ? "ant"
            : combatant.Pid == WorldSession.RadscorpionPid ? "scorpion"
            : "human";
        if (_creatureIcons.TryGetValue(kind, out Texture2D? existing)) return existing;

        const int w = 24, h = 24;
        using var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        Color bg = kind switch
        {
            "ant" => new Color("2a1412"),
            "scorpion" => new Color("291d12"),
            _ => new Color("15231b")
        };
        Color fg = kind switch
        {
            "ant" => new Color("e06a52"),
            "scorpion" => new Color("d9a34a"),
            "player" => new Color("66ee55"),
            _ => new Color("d8b46a")
        };
        img.Fill(bg);
        for (int i = 0; i < w; i++)
        {
            img.SetPixel(i, 0, fg);
            img.SetPixel(i, h - 1, fg);
            img.SetPixel(0, i, fg);
            img.SetPixel(w - 1, i, fg);
        }
        // Simple high-contrast pixel silhouette emblem inside the 24x24 portrait frame
        void Box(int x0, int y0, int x1, int y1, Color c)
        {
            for (int y = Math.Max(1, y0); y <= Math.Min(h - 2, y1); y++)
                for (int x = Math.Max(1, x0); x <= Math.Min(w - 2, x1); x++)
                    img.SetPixel(x, y, c);
        }
        if (kind == "ant")
        {
            Box(5, 8, 9, 13, fg); Box(10, 10, 14, 15, fg); Box(15, 11, 20, 16, fg); // head, thorax, abdomen
            Box(4, 6, 6, 8, fg); Box(6, 15, 7, 19, fg); Box(11, 16, 12, 19, fg); Box(16, 17, 17, 19, fg);
        }
        else if (kind == "scorpion")
        {
            Box(8, 12, 16, 17, fg); Box(4, 9, 7, 12, fg); // claws + body
            Box(15, 8, 19, 12, fg); Box(12, 5, 16, 8, fg); Box(10, 6, 12, 8, new Color("f7e46b")); // curved stinger tail
            Box(8, 18, 9, 20, fg); Box(11, 18, 12, 20, fg); Box(14, 18, 15, 20, fg);
        }
        else
        {
            Box(9, 4, 14, 9, fg); Box(7, 10, 16, 17, fg); Box(8, 18, 10, 21, fg); Box(13, 18, 15, 21, fg);
        }

        Texture2D tex = _resources.Own(ImageTexture.CreateFromImage(img));
        _creatureIcons[kind] = tex;
        return tex;
    }

    private static string CompactName(string name) => name.Length <= 15 ? name : name[..14] + "…";
    private static string SanitizeName(string raw) => raw.Replace(':', '_').Replace('/', '_').Replace(' ', '_');
    private static void ClearChildren(Node parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    public override void _ExitTree() => _resources.Dispose();
}
