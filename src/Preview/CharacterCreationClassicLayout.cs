using System;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Native character editor presentation; the existing controls retain all draft validation.</summary>
public partial class CharacterCreationWindow
{
    private NativeInterfaceCanvas _creationCanvas = null!;
    private readonly HudDigitCounter[] _classicCreationSpecial = new HudDigitCounter[7];
    private readonly BaseButton[] _classicCreationAdjustments = new BaseButton[14];
    private readonly Label[] _creationStatNames = new Label[7], _creationSkillValues = new Label[CharacterSkill.Count],
        _creationConditions = new Label[8], _creationDerived = new Label[10];
    private readonly Label[] _creationRightTraitNames = new Label[8];
    private readonly Button[] _creationRightTraitHits = new Button[8];
    private HudDigitCounter _creationPoints = null!, _creationTags = null!;
    private MechanicalHudButton _classicCreationStart = null!;
    private Label _creationCardTitle = null!;
    private RichTextLabel _creationCardText = null!;
    private TextureRect _creationCardArt = null!;
    private PlayerCharacter? _creationDraft;
    private string _creationDescriptionFamily = "derived-stat", _creationDescriptionIndex = "0";
    private static readonly string[] CreationConditionKeys = { "hit-points", "poison", "radiation", "eye-damage", "right-arm", "left-arm", "right-leg", "left-leg" };
    private static readonly Color CreationDim = new("164600");
    private static JsonElement _creationCards;
    public CharacterModelPreview ModelPreview { get; private set; } = null!;
    private Label _appearanceStatus = null!;
    private CharacterAppearance? _editingAppearance;
    private MechanicalHudButton _appearancePrevious = null!, _appearanceNext = null!;
    public string SpecialDisplay(int index) => _classicCreationSpecial[index].DisplayText;
    public string AttributePointsDisplay => _creationPoints.DisplayText;
    public string TagsRemainingDisplay => _creationTags.DisplayText;

    private void ConfigureClassicCreationLayout(ScrollContainer originalScroll)
    {
        ClassicInterfaceSkin.Apply(this, "character-create", new Rect2()); originalScroll.Hide();
        _creationCanvas = new NativeInterfaceCanvas { Name = "ClassicCreationCanvas", Role = "character-create" }; AddChild(_creationCanvas);
        // Keep summary/choice state for the established API; selection itself has a separate window.
        _choices.Hide(); _sheet.Hide(); _remaining.Hide();
        CreationPlace(_name, new(14, 3, 133, 24), 103);
        _name.PlaceholderText = "NAME"; _name.Alignment = HorizontalAlignment.Center;
        _name.AddThemeColorOverride("font_color", ClassicUiFonts.Gold); _name.AddThemeColorOverride("font_placeholder_color", ClassicUiFonts.Gold);
        _name.AddThemeStyleboxOverride("normal", new StyleBoxEmpty()); _name.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _creationCanvas.Stencil("CreationAgeCaption", "AGE", new(155, 3, 38, 24));
        CreationPlace(_age, new(193, 3, 38, 24), 103);
        ClassicUiFonts.Apply(_age.GetLineEdit(), 103); _age.GetLineEdit().AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _age.GetLineEdit().AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        _gender.Clear(); _gender.AddItem("MALE", 0); _gender.AddItem("FEMALE", 1);
        CreationPlace(_gender, new(238, 3, 78, 24), 103);
        _gender.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        foreach (string state in new[] { "normal", "hover", "pressed", "focus" }) _gender.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        for (int i = 0; i < 7; i++)
        {
            int stat = i;
            _creationCanvas.Cover(new(57, 37 + 33 * i, 34, 25));
            _classicCreationSpecial[i] = _creationCanvas.Counter($"ClassicCreationSpecial{i}", new(58, 37 + 33 * i, 31, 22), 5, 2);
            _creationStatNames[i] = CreationText($"CreationStatDescription{i}", "", new(103, 44 + 33 * i, 52, 12));
            _classicCreationAdjustments[i * 2] = CreationImageButton($"ClassicSpecialPlus{i}", new(150, 40 + 33 * i, 17, 11), "stplsoff", "stplson",
                () => { if (_editor.Visible) _special[stat].Value = Math.Min(10, _special[stat].Value + 1); });
            _classicCreationAdjustments[i * 2 + 1] = CreationImageButton($"ClassicSpecialMinus{i}", new(150, 52 + 33 * i, 17, 11), "stnegoff", "stnegon",
                () => { if (_editor.Visible) _special[stat].Value = Math.Max(1, _special[stat].Value - 1); });
            CreationHit($"CreationDescribeStat{i}", new(16, 36 + 33 * i, 132, 27), () => DescribeCreation("special", stat.ToString()));
        }
        _creationCanvas.Stencil("CreationCharacterPointsTitle", "CHAR POINTS", new(14, 276, 111, 25));
        _creationCanvas.Cover(new(127, 277, 34, 25));
        _creationPoints = _creationCanvas.Counter("CreationCharacterPoints", new(128, 278, 31, 22), 5, 2);
        for (int i = 0; i < 8; i++)
        {
            int condition = i;
            _creationConditions[i] = CreationText($"CreationCondition{i}", "", new(194, 44 + 13 * i, 121, 12));
            CreationClickHit($"CreationDescribeCondition{i}", new(192, 43 + 13 * i, 125, 13), () => DescribeCreation("status", CreationConditionKeys[condition]));
        }
        for (int i = 0; i < 10; i++)
        {
            int derived = i;
            _creationDerived[i] = CreationText($"CreationDerived{i}", "", new(194, 178 + 12.1f * i, 121, 12));
            CreationClickHit($"CreationDescribeDerived{i}", new(192, 177 + 12.1f * i, 125, 13), () => DescribeCreation("derived-stat", derived.ToString()));
        }
        AddCreationPortrait();
        _creationCanvas.Stencil("CreationSkillsTitle", "SKILLS", new(427, 3, 199, 24));
        for (int i = 0; i < CharacterSkill.Count; i++)
        {
            int skill = i; float y = 28 + 10.4f * i;
            CreationChoice(_tags[i], new(425, y, 141, 12));
            _tags[i].MouseEntered += () => DescribeCreation("skill", skill.ToString());
            _creationSkillValues[i] = CreationText($"CreationSkillValue{i}", "", new(566, y, 38, 12));
            _creationSkillValues[i].HorizontalAlignment = HorizontalAlignment.Right;
        }
        _creationCanvas.Stencil("CreationTagsTitle", "TAG SKILLS", new(397, 230, 120, 24));
        _creationCanvas.Cover(new(522, 228, 34, 25));
        _creationTags = _creationCanvas.Counter("CreationTagsRemaining", new(523, 230, 31, 22), 3, 2);
        _creationCanvas.Stencil("CreationTraitsTitle", "OPTIONAL TRAITS", new(20, 325, 294, 25));
        for (int i = 0; i < _traits.Length; i++)
        {
            int trait = i;
            CreationChoice(_traits[i], new(i < 8 ? 23 : 298, 352 + i % 8 * 13, i < 8 ? 135 : 17, 11));
            _traits[i].AddThemeConstantOverride("h_separation", 7);
            if (i >= 8)
            {
                // The right column draws its names left of the buttons, as the original does; they follow the button's
                // states (hover, selected, focus, unavailable) and toggle it on click, as the left column's names do.
                _creationRightTraitNames[i - 8] = CreationText($"CreationTraitName{i}", "", new(177, 353 + i % 8 * 13, 117, 11));
                CheckBox box = _traits[i];
                var hit = new Button { Name = $"CreationTraitDescription{i}", Position = new(176, 352 + i % 8 * 13), Size = new(119, 12),
                    Flat = true, FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
                foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" }) hit.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
                _creationCanvas.AddChild(hit);
                _creationRightTraitHits[i - 8] = hit;
                hit.MouseEntered += () => { DescribeCreation("trait", trait.ToString()); RefreshRightTraitName(trait); };
                hit.MouseExited += () => RefreshRightTraitName(trait);
                hit.Pressed += () => { if (!box.Disabled) { box.ButtonPressed = !box.ButtonPressed; box.GrabFocus(); } };
                box.MouseEntered += () => RefreshRightTraitName(trait);
                box.MouseExited += () => RefreshRightTraitName(trait);
                box.FocusEntered += () => RefreshRightTraitName(trait);
                box.FocusExited += () => RefreshRightTraitName(trait);
                box.Toggled += _ => RefreshRightTraitName(trait);
            }
            _traits[i].MouseEntered += () => DescribeCreation("trait", trait.ToString());
        }
        _creationCardTitle = CreationText("CreationCardTitle", "", new(350, 273, 270, 24), 103, new("211708"));
        _creationCardText = _creationCanvas.Monitor("CreationCardDescription", "", new(350, 312, 132, 119), 9);
        _creationCardText.AddThemeColorOverride("default_color", new Color("211708"));
        _creationCardArt = new TextureRect { Name = "CreationCardArtwork", Position = new(484, 309), Size = new(140, 117),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore };
        _creationCanvas.AddChild(_creationCardArt);
        CreationPlace(_problem, new(349, 433, 273, 12)); _problem.AutowrapMode = TextServer.AutowrapMode.Off;
        _problem.ClipText = true; _problem.AddThemeColorOverride("font_color", new Color("682a08"));
        _creationCanvas.StencilledHotspotButton("CreationOptions", new(341, 451, 100, 27), "OPTIONS", () => { }, false, new(4, 1))
            .TooltipText = "Opções de arquivo de personagem ainda indisponíveis.";
        _classicCreationStart = _creationCanvas.StencilledHotspotButton("ClassicCreationStart", new(445, 451, 92, 27), "DONE",
            () => { if (CanStart) GetOkButton().EmitSignal(BaseButton.SignalName.Pressed); }, redButtonPosition: new(12, 1));
        _creationCanvas.StencilledHotspotButton("CreationCancel", new(540, 451, 94, 27), "CANCEL", () => EmitSignal(SignalName.Canceled), redButtonPosition: new(14, 1));
        GetOkButton().Hide();
    }

    private void CreationPlace(Control control, Rect2 rect, int font = 101)
    {
        control.Reparent(_creationCanvas, false); control.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        control.CustomMinimumSize = Vector2.Zero; ClassicUiFonts.Apply(control, font);
        control.Position = rect.Position; control.Size = rect.Size; control.ClipContents = true;
    }
    private Label CreationText(string name, string text, Rect2 rect, int font = 101, Color? color = null)
    {
        var label = _creationCanvas.Label(name, text, rect, ClassicUiFonts.NativeSize(font), color ?? ClassicUiFonts.Green);
        ClassicUiFonts.Apply(label, font); label.AutowrapMode = TextServer.AutowrapMode.Off; label.ClipText = true; label.Size = rect.Size; return label;
    }
    private void CreationChoice(CheckBox box, Rect2 rect)
    {
        CreationPlace(box, rect); box.ClipText = true;
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" }) box.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        var off = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/tgskloff").Texture;
        var on = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/tgsklon").Texture;
        box.AddThemeIconOverride("unchecked", off); box.AddThemeIconOverride("checked", on);
        box.AddThemeIconOverride("unchecked_disabled", off); box.AddThemeIconOverride("checked_disabled", on);
        box.AddThemeColorOverride("font_color", ClassicUiFonts.Green); box.AddThemeColorOverride("font_disabled_color", new Color("164600"));
        box.SetMeta("asset_id", "vanilla:art/intrface/tgskloff"); box.SetMeta("pressed_asset_id", "vanilla:art/intrface/tgsklon"); box.Size = rect.Size;
    }
    private MechanicalHudButton CreationImageButton(string name, Rect2 rect, string normal, string pressed, Action action)
    {
        var button = new MechanicalHudButton { Name = name, Position = rect.Position, Size = rect.Size,
            TextureNormal = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + normal).Texture,
            TexturePressed = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + pressed).Texture,
            IgnoreTextureSize = true, StretchMode = TextureButton.StretchModeEnum.Scale, MoveOnPress = false, TintOnPress = false,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        button.SetMeta("asset_id", "vanilla:art/intrface/" + normal); button.SetMeta("pressed_asset_id", "vanilla:art/intrface/" + pressed);
        _creationCanvas.AddChild(button); button.Pressed += action; return button;
    }
    // A right-column trait name takes the colour its button would give it, in Button's own order of states.
    internal Color RightTraitNameColor(int trait)
    {
        CheckBox box = _traits[trait];
        bool hovered = box.IsHovered() || _creationRightTraitHits[trait - 8]?.IsHovered() == true;
        string state = box.Disabled ? "font_disabled_color"
            : box.ButtonPressed && hovered ? "font_hover_pressed_color"
            : box.ButtonPressed ? "font_pressed_color"
            : hovered ? "font_hover_color"
            : box.HasFocus() ? "font_focus_color"
            : "font_color";
        return box.GetThemeColor(state);
    }
    private void RefreshRightTraitName(int trait)
    {
        if (_creationRightTraitNames[trait - 8] is { } name) name.AddThemeColorOverride("font_color", RightTraitNameColor(trait));
    }
    private void CreationHit(string name, Rect2 rect, Action action, bool onHover = true)
    {
        var button = new Button { Name = name, Position = rect.Position, Size = rect.Size, Flat = true, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" }) button.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        _creationCanvas.AddChild(button); button.Pressed += action;
        if (onHover) button.MouseEntered += action;
    }
    private void CreationClickHit(string name, Rect2 rect, Action action) => CreationHit(name, rect, action, onHover: false);
    private void AddCreationPortrait()
    {
        var source = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/edtredt"); Vector2 ratio = source.Texture.GetSize() / source.NativeSize;
        var frame = new NinePatchRect { Name = "CreationPortraitFrame", Position = new(334, 39), Size = new(82, 164),
            Texture = new AtlasTexture { Atlas = source.Texture, Region = new(new Vector2(174, 35) * ratio, new Vector2(154, 126) * ratio), FilterClip = true },
            PatchMarginLeft = 8, PatchMarginRight = 8, PatchMarginTop = 8, PatchMarginBottom = 8,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.SetMeta("asset_id", source.StableId); _creationCanvas.AddChild(frame);
        ModelPreview = CharacterModelPreview.AddSideAndMini(_creationCanvas, "CreationCharacterPortrait", new(342, 48));
        _appearancePrevious = CreationImageButton("AppearancePrevious", new(348, 207, 24, 13), "slu", "sld", () => CycleAppearance(-1));
        _appearanceNext = CreationImageButton("AppearanceNext", new(377, 207, 24, 13), "sru", "srd", () => CycleAppearance(1));
        _appearancePrevious.TooltipText = "Modelo anterior"; _appearanceNext.TooltipText = "Próximo modelo";
        _appearanceStatus = CreationText("AppearanceStatus", "", new(334, 222, 82, 10));
        _appearanceStatus.HorizontalAlignment = HorizontalAlignment.Center;
    }
    private void RefreshClassicCreationStats(PlayerCharacter character)
    {
        if (_classicCreationSpecial[0] == null || _texts == null) return;
        _creationDraft = character;
        ModelPreview.SetAppearance(_editor.Visible ? _editingAppearance ?? CharacterAppearanceCatalog.Default : CharacterAppearanceCatalog.For(character));
        var custom = CharacterAppearanceCatalog.Custom(character.Gender);
        int appearanceIndex = Array.FindIndex(custom, a => a.Id == ModelPreview.AppearanceId);
        _appearanceStatus.Text = appearanceIndex >= 0 ? $"{appearanceIndex + 1:00}/{custom.Length:00}" : CharacterAppearanceCatalog.For(character).Label;
        _appearanceStatus.TooltipText = $"{_editingAppearance?.Label ?? _appearanceStatus.Text}. Arraste a miniatura para girar; clique para ampliar.";
        _appearancePrevious.Disabled = _appearanceNext.Disabled = !_editor.Visible || custom.Length < 2;
        _appearanceStatus.SetMeta("pending_count", 0);
        int[] values = character.Effective.ToArray();
        for (int i = 0; i < 7; i++)
        {
            _classicCreationSpecial[i].SetValue(values[i]); _creationStatNames[i].Text = _texts.StatValueDescription(Math.Clamp(values[i], 1, 10));
            _classicCreationAdjustments[i * 2].Disabled = !_editor.Visible || _special[i].Value >= 10;
            _classicCreationAdjustments[i * 2 + 1].Disabled = !_editor.Visible || _special[i].Value <= 1;
        }
        _creationPoints.SetValue(PlayerCharacter.SpecialTotal - character.Base.ToArray().Sum());
        _creationTags.SetValue(PlayerCharacter.Tags - character.TaggedSkills.Count);
        for (int i = 8; i < _traits.Length; i++)
        {
            _creationRightTraitNames[i - 8].Text = _texts.Trait(i);
            _traits[i].Text = ""; _traits[i].Size = new(17, 11);
            RefreshRightTraitName(i);
        }
        for (int i = 0; i < CharacterSkill.Count; i++) { _tags[i].Text = _texts.Skill(i); _creationSkillValues[i].Text = character.Skill(i) + "%"; }
        _creationConditions[0].Text = $"{CreationEditor(300, "Hit Points")} {character.BaseMaxHitPoints}/{character.BaseMaxHitPoints}";
        string[] conditions = { "Poisoned", "Radiated", "Eye Damage", "Crippled Right Arm", "Crippled Left Arm", "Crippled Right Leg", "Crippled Left Leg" };
        for (int i = 0; i < conditions.Length; i++) { _creationConditions[i + 1].Text = CreationEditor(312 + i, conditions[i]); }
        var stats = DerivedCombatStats.ForPlayer(character);
        (int Id, string Name, string Value)[] derived = {
            (302,"Armor Class",stats.ArmorClass.ToString()),(301,"Action Points",stats.MaxActionPoints.ToString()),(311,"Carry Weight",character.CarryWeight.ToString()),
            (304,"Melee Damage",stats.MeleeDamage.ToString()),(305,"Damage Res.",stats.Resistance(DamageType.Normal)+"%"),(306,"Poison Res.",character.PoisonResistance+"%"),
            (307,"Radiation Res.",character.RadiationResistance+"%"),(308,"Sequence",stats.Sequence.ToString()),(309,"Healing Rate",character.HealingRate.ToString()),(310,"Critical Chance",stats.CriticalChance+"%") };
        for (int i = 0; i < derived.Length; i++) _creationDerived[i].Text = $"{CreationEditor(derived[i].Id, derived[i].Name)}  {derived[i].Value}";
        _classicCreationStart.Disabled = Selected == null;
        ShowCreationDescription();
    }
    private void EnsureEditingAppearance(int gender)
    {
        if (_editingAppearance == null || _editingAppearance.Gender == gender) return;
        var oldChoices = CharacterAppearanceCatalog.Custom(_editingAppearance?.Gender ?? gender);
        int index = Array.FindIndex(oldChoices, a => a.Id == _editingAppearance?.Id);
        var choices = CharacterAppearanceCatalog.Custom(gender);
        _editingAppearance = choices.Length > 0 ? choices[Math.Clamp(index, 0, choices.Length - 1)] : CharacterAppearanceCatalog.Default;
    }
    private void CycleAppearance(int direction)
    {
        if (!_editor.Visible) return;
        var choices = CharacterAppearanceCatalog.Custom(_gender.Selected);
        if (choices.Length == 0) return;
        int index = Array.FindIndex(choices, a => a.Id == _editingAppearance?.Id);
        int next = index < 0 ? (direction > 0 ? 0 : choices.Length - 1) : (index + direction + choices.Length) % choices.Length;
        _editingAppearance = choices[next]; Changed();
    }
    private string CreationEditor(int id, string fallback) => _texts?.Editor(id) is { Length: > 0 } value ? value : fallback;
    private void DescribeCreation(string family, string index) { _creationDescriptionFamily = family; _creationDescriptionIndex = index; ShowCreationDescription(); }
    private void ShowCreationDescription()
    {
        if (_texts == null || _creationDraft == null || _creationCardTitle == null) return;
        int.TryParse(_creationDescriptionIndex, out int index);
        switch (_creationDescriptionFamily)
        {
            case "special": _creationCardTitle.Text = _texts.Stat(index); _creationCardText.Text = _texts.StatDescription(index); break;
            case "skill": _creationCardTitle.Text = _texts.Skill(index); _creationCardText.Text = _texts.SkillDescription(index); break;
            case "trait": _creationCardTitle.Text = _texts.Trait(index); _creationCardText.Text = _texts.TraitDescription(index); break;
            case "status":
                int condition = Array.IndexOf(CreationConditionKeys, _creationDescriptionIndex);
                _creationCardTitle.Text = condition >= 0 ? _creationConditions[condition].Text : _creationDescriptionIndex;
                _creationCardText.Text = condition == 0 ? _texts.StatDescription(7) : condition > 0 ? _texts.Editor(399 + condition) : ""; break;
            default:
                int[] ids = { 9, 8, 12, 11, 24, 32, 31, 13, 14, 15 };
                _creationCardTitle.Text = _texts.Stat(ids[Math.Clamp(index, 0, ids.Length - 1)]); _creationCardText.Text = _texts.StatDescription(ids[Math.Clamp(index, 0, ids.Length - 1)]); break;
        }
        ApplyCreationInfoHighlight();
        if (_creationCards.ValueKind == JsonValueKind.Undefined)
        { using var json = JsonDocument.Parse(FileAccess.GetFileAsString("res://ui/classic-cards/bindings.json")); _creationCards = json.RootElement.GetProperty("families").Clone(); }
        string? id = _creationCards.TryGetProperty(_creationDescriptionFamily, out var group) && group.TryGetProperty(_creationDescriptionIndex, out var asset) ? asset.GetString() : null;
        _creationCardArt.Visible = id != null;
        if (id != null) { _creationCardArt.Texture = ClassicInterfaceAssets.GetAsset(id).Texture; _creationCardArt.SetMeta("asset_id", id); }
        _creationCardText.Size = new(id == null ? 270 : 132, 119);
    }
    // Backlog #11/#12 também na criação: a condição/atributo secundário descrito no cartão fica levemente realçado.
    private void ApplyCreationInfoHighlight()
    {
        var greenHighlight = new Color("e8ffb8");
        var dimHighlight = new Color("5ca83c");
        int condition = _creationDescriptionFamily == "status" ? Array.IndexOf(CreationConditionKeys, _creationDescriptionIndex) : -1;
        int derived = _creationDescriptionFamily == "derived-stat" && int.TryParse(_creationDescriptionIndex, out int d) ? d : -1;
        for (int i = 0; i < _creationConditions.Length; i++)
        {
            Color color = i == condition
                ? (i == 0 ? greenHighlight : dimHighlight)
                : (i == 0 ? ClassicUiFonts.Green : CreationDim); // Personagem novo: só Hit Points aceso.
            _creationConditions[i]?.AddThemeColorOverride("font_color", color);
        }
        for (int i = 0; i < _creationDerived.Length; i++)
            _creationDerived[i]?.AddThemeColorOverride("font_color", i == derived ? greenHighlight : ClassicUiFonts.Green);
    }
}
