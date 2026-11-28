using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public sealed record CharacterKillEntry(string Name, int Count);
/// <summary>A presentation snapshot of the open session; skill edits still use its original SkillSpending transaction.</summary>
public sealed record CharacterSheetPresentation(int Level, int Experience, int HitPoints, int MaxHitPoints, bool Poisoned,
    DamageFlags Crippled, int? Karma, int? ArroyoReputation, DerivedCombatStats Stats, CharacterKillEntry[] Kills, int Radiation = 0,
    bool RadAwayAddicted = false);

public partial class SkillSheetWindow
{
    private NativeInterfaceCanvas _classic = null!;
    private readonly HudDigitCounter[] _classicSpecial = new HudDigitCounter[7];
    private readonly Label[] _specialDescription = new Label[7], _skillPercent = new Label[CharacterSkill.Count];
    private readonly Label[] _conditions = new Label[8], _derived = new Label[10];
    private Label _namePlate = null!, _agePlate = null!, _genderPlate = null!, _level = null!, _xp = null!, _nextLevel = null!;
    private Label _cardTitle = null!, _cardFormula = null!;
    private Label _folderHeading = null!;
    private RichTextLabel _cardDescription = null!;
    private HudDigitCounter _skillPoints = null!;
    private ItemList _folderList = null!;
    private Control _killCountOverlay = null!;
    private readonly List<Label> _killCountLabels = new();
    private readonly List<int> _killCountValues = new();
    private TextureRect _folderArt = null!, _cardArt = null!;
    private readonly List<(string Title, string Description, string? Card)> _folderEntries = new();
    private int _selectedSkill = CharacterSkill.SmallGuns;
    // Backlog #11/#12: linha de condição/atributo secundário clicada fica levemente realçada.
    private int _selectedCondition = -1, _selectedDerived = -1;
    private readonly bool[] _conditionActive = new bool[8];
    private string _folder = "perks";
    private bool _showingSkill = true;
    private Button _selectedSkillMinus = null!, _selectedSkillPlus = null!;
    private static JsonElement _cardBindings;
    private static readonly Color SheetGreen = ClassicUiFonts.Green, SheetDim = new("164600"),
        SheetHighlight = new("e8ffb8"), SheetDimHighlight = new("5ca83c"), PaperInk = new("211708");
    public string SelectedFolder => _folder;
    public int SelectedSkill => _selectedSkill;
    public int SelectedConditionIndex => _selectedCondition;
    public int SelectedDerivedIndex => _selectedDerived;
    public Color ConditionFontColor(int index) => _conditions[index].GetThemeColor("font_color");
    public Color DerivedFontColor(int index) => _derived[index].GetThemeColor("font_color");
    public string FolderText => string.Join("\n", Enumerable.Range(0, _folderList.ItemCount).Select(i => _folderList.GetItemText(i)
        + (_folder == "kills" && i < _killCountValues.Count ? $" {_killCountValues[i]}" : "")));
    public string DescriptionText => _cardDescription.Text;
    public string SpecialDisplay(int index) => _classicSpecial[index].DisplayText;

    private void ConfigureClassicSheetLayout(Button cancel)
    {
        ClassicInterfaceSkin.Apply(this, "character", new Rect2());
        _classic = new NativeInterfaceCanvas { Name = "ClassicCharacterCanvas", Role = "character" }; AddChild(_classic);
        _classic.AddChild(_header); _header.Hide(); _classic.AddChild(_points); _points.Hide();
        _namePlate = Text("SheetName", "", new(14, 4, 133, 24), ClassicUiFonts.Gold, 103);
        _agePlate = Text("SheetAge", "", new(156, 4, 74, 24), ClassicUiFonts.Gold, 103);
        _genderPlate = Text("SheetGender", "", new(237, 4, 77, 24), ClassicUiFonts.Gold, 103);
        foreach (var label in new[] { _namePlate, _agePlate, _genderPlate }) label.HorizontalAlignment = HorizontalAlignment.Center;
        for (int i = 0; i < 7; i++)
        {
            int stat = i;
            _classicSpecial[i] = _classic.Counter($"ClassicSpecial{i}", new(58, 37 + 33 * i, 31, 22), 0, 2);
            _specialDescription[i] = Text($"SheetStatDescription{i}", "", new(103, 44 + 33 * i, 54, 12));
            var select = PlainButton($"SheetStat{i}", "", new(15, 36 + 33 * i, 145, 26), () => SelectStat(stat));
            select.TooltipText = "Descrição do atributo";
        }
        for (int i = 0; i < _conditions.Length; i++)
        {
            int condition = i;
            _conditions[i] = Text($"SheetCondition{i}", "", new(194, 45 + i * 13, 121, 12));
            PlainButton($"SheetSelectCondition{i}", "", new(192, 44 + i * 13, 124, 13), () => SelectCondition(condition));
        }
        for (int i = 0; i < _derived.Length; i++)
        {
            int derived = i;
            _derived[i] = Text($"SheetDerived{i}", "", new(194, 179 + i * 12.1f, 121, 12));
            PlainButton($"SheetSelectDerived{i}", "", new(192, 178 + i * 12.1f, 124, 13), () => SelectDerived(derived));
        }
        _level = Text("SheetLevel", "", new(28, 281, 128, 10));
        _xp = Text("SheetExperience", "", new(28, 291, 128, 10));
        _nextLevel = Text("SheetNextLevel", "", new(28, 301, 128, 10));
        PlainButton("SheetSelectLevel", "", new(26, 280, 132, 11), () => SelectProgress(0));
        PlainButton("SheetSelectExperience", "", new(26, 291, 132, 10), () => SelectProgress(1));
        PlainButton("SheetSelectNextLevel", "", new(26, 301, 132, 11), () => SelectProgress(2));

        Text("SheetSkillsTitle", "SKILLS", new(430, 3, 191, 23), ClassicUiFonts.Gold, 103);
        AddPortrait();
        var (stepNormal, stepHover, stepPressed, stepDisabled) = BuildStepperStyles();
        for (int i = 0; i < CharacterSkill.Count; i++)
        {
            int skill = i; float y = 35 + i * 10.3f;
            PlainButton($"SheetSelectSkill{i}", "", new(423, y - 1, 158, 11), () => SelectSkill(skill));
            Place(_values[i], new(425, y, 118, 11));
            _values[i].MouseFilter = Control.MouseFilterEnum.Ignore;
            _skillPercent[i] = Text($"SheetSkillPercent{i}", "", new(544, y, 36, 11));
            _skillPercent[i].HorizontalAlignment = HorizontalAlignment.Right;
            Place(_minus[i], new(584, y - 1, 16, 12)); Place(_plus[i], new(602, y - 1, 16, 12));
            _minus[i].FocusMode = Control.FocusModeEnum.None;
            _plus[i].FocusMode = Control.FocusModeEnum.None;
            _minus[i].TooltipText = "Diminuir perícia selecionada";
            _plus[i].TooltipText = "Aumentar perícia selecionada";
            StyleStepperButton(_minus[i], stepNormal, stepHover, stepPressed, stepDisabled);
            StyleStepperButton(_plus[i], stepNormal, stepHover, stepPressed, stepDisabled);
        }
        Text("SheetPointsTitle", "SKILL POINTS", new(349, 231, 161, 24), ClassicUiFonts.Gold, 103);
        _skillPoints = _classic.Counter("SheetSkillPointsCounter", new(523, 230, 31, 22), 0, 2);
        _selectedSkillMinus = new Button { Name = "SheetSkillMinusCurrent", Text = "−", TooltipText = "Diminuir a perícia em foco" };
        _selectedSkillPlus = new Button { Name = "SheetSkillPlusCurrent", Text = "+", TooltipText = "Aumentar a perícia em foco" };
        _selectedSkillMinus.Pressed += () => Subtract(_selectedSkill);
        _selectedSkillPlus.Pressed += () => Add(_selectedSkill);
        Place(_selectedSkillMinus, new(558, 229, 32, 24));
        Place(_selectedSkillPlus, new(594, 229, 32, 24));
        ClassicUiFonts.Apply(_selectedSkillMinus, 103);
        ClassicUiFonts.Apply(_selectedSkillPlus, 103);
        StyleStepperButton(_selectedSkillMinus, stepNormal, stepHover, stepPressed, stepDisabled);
        StyleStepperButton(_selectedSkillPlus, stepNormal, stepHover, stepPressed, stepDisabled);
        _folderArt = Artwork("SheetFolderArtwork", "vanilla:art/intrface/perksfdr", new(12, 327, 318, 33));
        PlainButton("SheetPerksTab", "PERKS", new(19, 332, 98, 25), () => SelectFolder("perks"), 103);
        PlainButton("SheetKarmaTab", "KARMA", new(118, 332, 98, 25), () => SelectFolder("karma"), 103);
        PlainButton("SheetKillsTab", "KILLS", new(218, 332, 98, 25), () => SelectFolder("kills"), 103);
        _folderHeading = Text("SheetFolderHeading", "", new(27, 357, 288, 11)); _folderHeading.HorizontalAlignment = HorizontalAlignment.Center;
        _folderList = new ItemList { Name = "SheetFolderList", Position = new(27, 370), Size = new(288, 101),
            SelectMode = ItemList.SelectModeEnum.Single, AllowRmbSelect = false };
        ClassicUiFonts.Apply(_folderList); _folderList.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _folderList.AddThemeColorOverride("font_color", SheetGreen); _folderList.AddThemeColorOverride("font_selected_color", Colors.White);
        _classic.AddChild(_folderList); _folderList.ItemSelected += index => SelectFolderEntry((int)index);
        _killCountOverlay = new Control { Name = "SheetKillCounts", Position = new(27, 370), Size = new(288, 101),
            MouseFilter = Control.MouseFilterEnum.Ignore, ClipContents = true };
        _classic.AddChild(_killCountOverlay);
        _cardTitle = Text("SheetCardTitle", "", new(350, 273, 270, 24), PaperInk, 103);
        _cardFormula = Text("SheetCardFormula", "", new(350, 299, 270, 12), PaperInk);
        _cardDescription = _classic.Monitor("SheetCardDescription", "", new(350, 317, 132, 119), 9);
        ClassicUiFonts.Apply(_cardDescription); _cardDescription.AddThemeColorOverride("default_color", PaperInk);
        _cardArt = new TextureRect { Name = "SheetCardArtwork", Position = new(484, 309), Size = new(140, 117),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _classic.AddChild(_cardArt);
        _classic.AddChild(_message); Place(_message, new(349, 434, 272, 11)); _message.Modulate = Colors.White;
        _message.AddThemeColorOverride("font_color", new Color("632a0b"));
        GetOkButton().Hide(); cancel.Hide();
        _classic.StencilledHotspotButton("ClassicSheetPrint", new(341, 451, 100, 27), "PRINT", CopySheet, redButtonPosition: new(4, 1)).TooltipText = "Copiar ficha como texto";
        _classic.StencilledHotspotButton("ClassicSheetDone", new(445, 451, 92, 27), "DONE", () => GetOkButton().EmitSignal(BaseButton.SignalName.Pressed), redButtonPosition: new(12, 1));
        _classic.StencilledHotspotButton("ClassicSheetCancel", new(540, 451, 94, 27), "CANCEL", () => cancel.EmitSignal(BaseButton.SignalName.Pressed), redButtonPosition: new(14, 1));
    }

    private Label Text(string name, string value, Rect2 rect, Color? color = null, int font = 101)
    {
        var label = _classic.Label(name, value, rect, ClassicUiFonts.NativeSize(font), color ?? SheetGreen);
        ClassicUiFonts.Apply(label, font); label.AutowrapMode = TextServer.AutowrapMode.Off; label.Size = rect.Size;
        label.ClipText = true; return label;
    }
    private void Place(Control control, Rect2 rect)
    {
        if (control.GetParent() == null) _classic.AddChild(control); else control.Reparent(_classic, false);
        control.CustomMinimumSize = Vector2.Zero; control.Position = rect.Position; ClassicUiFonts.Apply(control);
        control.Size = rect.Size; control.ClipContents = true;
    }
    private Button PlainButton(string name, string value, Rect2 rect, Action action, int font = 101)
    {
        var button = new Button { Name = name, Text = value, Position = rect.Position, Flat = true,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand, ClipText = true };
        ClassicUiFonts.Apply(button, font);
        foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" }) button.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        button.AddThemeColorOverride("font_color", font == 103 ? ClassicUiFonts.Gold : SheetGreen);
        button.AddThemeColorOverride("font_hover_color", font == 103 ? new Color("c0a444") : Colors.White);
        _classic.AddChild(button); button.Size = rect.Size; button.Pressed += action; return button;
    }
    private TextureRect Artwork(string name, string id, Rect2 rect)
    {
        var source = ClassicInterfaceAssets.GetAsset(id);
        var image = new TextureRect { Name = name, Texture = source.Texture, Position = rect.Position, Size = rect.Size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore };
        image.SetMeta("asset_id", id); _classic.AddChild(image); return image;
    }
    private void RefreshClassicSheet()
    {
        if (_spending == null || _texts == null) return;
        PlayerCharacter sheet = _spending.Sheet; var snapshot = _presentation;
        _namePlate.Text = sheet.Name.ToUpperInvariant();
        _agePlate.Text = $"AGE {sheet.Age}"; _genderPlate.Text = sheet.Gender == 0 ? "MALE" : "FEMALE";
        int[] special = sheet.Effective.ToArray();
        for (int i = 0; i < 7; i++) { _classicSpecial[i].SetValue(special[i]); _specialDescription[i].Text = _texts.StatValueDescription(Math.Clamp(special[i], 1, 10)); }
        _level.Text = $"Level: {snapshot?.Level ?? 1}"; _xp.Text = $"Exp: {snapshot?.Experience ?? 0:N0}";
        int next = CharacterProgression.ExperienceForLevel(Math.Min(CharacterProgression.MaxLevel, (snapshot?.Level ?? 1) + 1));
        _nextLevel.Text = (snapshot?.Level ?? 1) == CharacterProgression.MaxLevel ? "Next Level: —" : $"Next Level: {next:N0}";
        _conditions[0].Text = $"{Editor(300, "Hit Points")} {snapshot?.HitPoints ?? sheet.BaseMaxHitPoints}/{snapshot?.MaxHitPoints ?? sheet.BaseMaxHitPoints}";
        DamageFlags crippled = snapshot?.Crippled ?? DamageFlags.None;
        (int Id, string Fallback, bool Active)[] conditions = {
            (312,"Poisoned",snapshot?.Poisoned == true),(313,"Radiated",snapshot?.Radiation > 0),(314,"Eye Damage",crippled.HasFlag(DamageFlags.Blind)),
            (315,"Crippled Right Arm",crippled.HasFlag(DamageFlags.CrippledRightArm)),(316,"Crippled Left Arm",crippled.HasFlag(DamageFlags.CrippledLeftArm)),
            (317,"Crippled Right Leg",crippled.HasFlag(DamageFlags.CrippledRightLeg)),(318,"Crippled Left Leg",crippled.HasFlag(DamageFlags.CrippledLeftLeg)) };
        for (int i = 0; i < conditions.Length; i++)
        {
            _conditions[i + 1].Text = Editor(conditions[i].Id, conditions[i].Fallback);
            _conditionActive[i + 1] = conditions[i].Active;
        }
        var stats = snapshot?.Stats ?? DerivedCombatStats.ForPlayer(sheet);
        (int Id, string Fallback, string Value)[] derived = {
            (302,"Armor Class",stats.ArmorClass.ToString()),(301,"Action Points",stats.MaxActionPoints.ToString()),(311,"Carry Weight",sheet.CarryWeight.ToString()),
            (304,"Melee Damage",stats.MeleeDamage.ToString()),(305,"Damage Res.",stats.Resistance(DamageType.Normal)+"%"),
            (306,"Poison Res.",sheet.PoisonResistance+"%"),(307,"Radiation Res.",sheet.RadiationResistance+"%"),
            (308,"Sequence",stats.Sequence.ToString()),(309,"Healing Rate",sheet.HealingRate.ToString()),(310,"Critical Chance",stats.CriticalChance+"%") };
        for (int i = 0; i < derived.Length; i++) _derived[i].Text = $"{Editor(derived[i].Id, derived[i].Fallback).Trim()}  {derived[i].Value}";
        for (int i = 0; i < CharacterSkill.Count; i++)
        {
            _skillPercent[i].Text = sheet.Skill(i) + "%";
            Color color = i == _selectedSkill ? Colors.White : SheetGreen;
            _values[i].AddThemeColorOverride("font_color", color); _skillPercent[i].AddThemeColorOverride("font_color", color);
            _minus[i].Visible = _plus[i].Visible = i == _selectedSkill;
            _values[i].TooltipText = $"{_texts.SkillDescription(i)}\nCusto: {SkillSpendingRules.Cost(sheet.Skill(i))} ponto(s).";
        }
        if (_selectedSkillMinus != null && _selectedSkillPlus != null)
        {
            _selectedSkillMinus.Disabled = _minus[_selectedSkill].Disabled;
            _selectedSkillPlus.Disabled = _plus[_selectedSkill].Disabled;
        }
        _skillPoints.SetValue(_spending.Unspent);
        ApplyInfoSelectionHighlight();
        RefreshFolder(); if (_showingSkill) ShowSkillCard();
    }
    private static (StyleBoxFlat Normal, StyleBoxFlat Hover, StyleBoxFlat Pressed, StyleBoxFlat Disabled) BuildStepperStyles()
    {
        StyleBoxFlat Box(string bg, string border) => new()
        {
            BgColor = new Color(bg), BorderColor = new Color(border),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 2, CornerRadiusTopRight = 2, CornerRadiusBottomLeft = 2, CornerRadiusBottomRight = 2,
            ContentMarginLeft = 1, ContentMarginRight = 1, ContentMarginTop = 0, ContentMarginBottom = 0
        };
        return (Box("1c2414", "6e853c"), Box("2d3d1e", "d0b44c"), Box("4a3b14", "ffe17d"), Box("0d140a", "164600"));
    }
    private static void StyleStepperButton(Button button, StyleBoxFlat normal, StyleBoxFlat hover, StyleBoxFlat pressed, StyleBoxFlat disabled)
    {
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        button.FocusMode = Control.FocusModeEnum.None;
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("disabled", disabled);
        button.AddThemeStyleboxOverride("focus", hover);
        button.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        button.AddThemeColorOverride("font_hover_color", new Color("fff0a8"));
        button.AddThemeColorOverride("font_pressed_color", Colors.White);
        button.AddThemeColorOverride("font_disabled_color", new Color("2a3a1e"));
    }
    private void ApplyInfoSelectionHighlight()
    {
        _conditionActive[0] = true; // Hit Points sempre aceso.
        for (int i = 0; i < _conditions.Length; i++)
        {
            Color color = i == _selectedCondition
                ? (_conditionActive[i] ? SheetHighlight : SheetDimHighlight)
                : (_conditionActive[i] ? SheetGreen : SheetDim);
            _conditions[i].AddThemeColorOverride("font_color", color);
        }
        for (int i = 0; i < _derived.Length; i++)
            _derived[i].AddThemeColorOverride("font_color", i == _selectedDerived ? SheetHighlight : SheetGreen);
    }
    private string Editor(int id, string fallback) => _texts?.Editor(id) is { Length: > 0 } value ? value : fallback;
    public void SelectSkill(int skill)
    {
        if (skill < 0 || skill >= CharacterSkill.Count || _spending == null) return;
        _selectedSkill = skill; _showingSkill = true; _selectedCondition = _selectedDerived = -1; RefreshClassicSheet();
    }
    private void ShowSkillCard()
    {
        if (_texts == null || _spending == null) return;
        var rule = CharacterSkill.Rules[_selectedSkill];
        string formula = _texts.Stat(rule.Stat1).ToUpperInvariant()[..Math.Min(2, _texts.Stat(rule.Stat1).Length)];
        if (rule.Stat2 >= 0) formula += " + " + _texts.Stat(rule.Stat2).ToUpperInvariant()[..Math.Min(2, _texts.Stat(rule.Stat2).Length)];
        _cardTitle.Text = _texts.Skill(_selectedSkill);
        _cardFormula.Text = $"Base: {rule.Default}% + {rule.Multiplier} × ({formula})";
        _cardDescription.Text = _texts.SkillDescription(_selectedSkill);
        SetCard(CardFor("skill", _selectedSkill.ToString()));
    }
    private void SelectStat(int stat)
    {
        if (_texts == null) return;
        _selectedCondition = _selectedDerived = -1; ApplyInfoSelectionHighlight();
        _showingSkill = false; _cardTitle.Text = _texts.Stat(stat); _cardFormula.Text = "";
        _cardDescription.Text = _texts.StatDescription(stat);
        SetCard(CardFor("special", stat.ToString()));
    }
    public void SelectDerived(int derived)
    {
        if (_texts == null || derived < 0 || derived >= _derived.Length) return;
        int[] statIds = { 9, 8, 12, 11, 24, 32, 31, 13, 14, 15 };
        _selectedDerived = derived; _selectedCondition = -1; ApplyInfoSelectionHighlight();
        _showingSkill = false; _cardTitle.Text = _texts.Stat(statIds[derived]); _cardFormula.Text = "";
        _cardDescription.Text = _texts.StatDescription(statIds[derived]); SetCard(CardFor("derived-stat", derived.ToString()));
    }
    public void SelectCondition(int condition)
    {
        if (_texts == null || condition < 0 || condition >= _conditions.Length) return;
        string[] keys = { "hit-points", "poison", "radiation", "eye-damage", "right-arm", "left-arm", "right-leg", "left-leg" };
        _selectedCondition = condition; _selectedDerived = -1; ApplyInfoSelectionHighlight();
        _showingSkill = false; _cardTitle.Text = _conditions[condition].Text; _cardFormula.Text = "";
        _cardDescription.Text = condition == 0 ? _texts.StatDescription(7) : _texts.Editor(399 + condition);
        SetCard(CardFor("status", keys[condition]));
    }
    private void SelectProgress(int progress)
    {
        if (_texts == null) return;
        _selectedCondition = _selectedDerived = -1; ApplyInfoSelectionHighlight();
        _showingSkill = false; _cardFormula.Text = "";
        _cardTitle.Text = progress == 0 ? "Level" : progress == 1 ? "Experience" : Editor(122, "Next Level");
        _cardDescription.Text = progress == 2 ? Editor(123, "") : _texts.PcStatDescription(progress + 1);
        SetCard(CardFor("status", progress == 0 ? "level" : progress == 1 ? "experience" : "next-level"));
    }
    public void SelectFolder(string folder)
    {
        if (folder is not ("perks" or "karma" or "kills")) return;
        _selectedCondition = _selectedDerived = -1; ApplyInfoSelectionHighlight();
        _folder = folder; _showingSkill = false; RefreshFolder();
        _cardTitle.Text = Editor(folder == "perks" ? 124 : folder == "karma" ? 125 : 126, folder == "perks" ? "Perks" : folder == "karma" ? "Karma" : "Kills");
        _cardFormula.Text = "";
        _cardDescription.Text = Editor(folder == "perks" ? 127 : folder == "karma" ? 128 : 129,
            folder == "kills" ? "Criaturas que você derrotou em sua jornada." : folder == "karma" ? "Sua reputação e como as pessoas reagem a você." : "Traits e habilidades especiais do personagem.");
        SetCard(CardFor("folder", folder == "karma" ? "reputation" : folder));
    }
    private void RefreshFolder()
    {
        if (_spending == null || _texts == null) return;
        _folderArt.Texture = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + (_folder == "perks" ? "perksfdr" : _folder == "karma" ? "karmafdr" : "killsfdr")).Texture;
        _folderArt.SetMeta("asset_id", "vanilla:art/intrface/" + (_folder == "perks" ? "perksfdr" : _folder == "karma" ? "karmafdr" : "killsfdr"));
        _folderList.Clear(); _folderEntries.Clear();
        foreach (var label in _killCountLabels) { _killCountOverlay.RemoveChild(label); label.QueueFree(); }
        _killCountLabels.Clear(); _killCountValues.Clear(); _killCountOverlay.Visible = _folder == "kills";
        _folderList.FixedColumnWidth = _folder == "kills" ? 248 : 0;
        void Add(string line, string description, string? card = null)
        { _folderList.AddItem(line); _folderEntries.Add((line, description, card)); }
        if (_folder == "perks")
        {
            _folderHeading.Text = _spending.Sheet.Perks.Chosen.Count > 0 ? "TRAITS / PERKS" : "TRAITS";
            foreach (var trait in _spending.Sheet.Traits) Add(_texts.Trait((int)trait), _texts.TraitDescription((int)trait), CardFor("trait", ((int)trait).ToString()));
            foreach (var perk in _spending.Sheet.Perks.Chosen.GroupBy(p => p.Perk)) Add(_texts.Perk(perk.Key) + (perk.Count() > 1 ? $" ({perk.Count()})" : ""), _texts.PerkDescription(perk.Key));
            if (_folderList.ItemCount == 0) Add("Nenhum trait ou perk", Editor(127, "Você ainda não possui habilidades especiais."));
        }
        else if (_folder == "karma")
        {
            _folderHeading.Text = "REPUTATION";
            Add(_presentation?.Karma is int karma ? $"Karma: {karma}" : "Karma: —", Editor(128, "Suas escolhas moldam sua reputação."));
            Add(_presentation?.ArroyoReputation is int rep ? $"Arroyo: {rep}" : "Arroyo: —", "Sua reputação entre os habitantes de Arroyo.");
            // CE characterEditorDrawKarmaFolder: the Addictions heading (editor.msg 4001/4101) and each addiction GVAR that is set
            // (1004 + index, 1104 + index); RadAway is index 4 (GVAR_RADAWAY_ADDICT, the only addiction the session models).
            if (_presentation?.RadAwayAddicted == true)
            {
                Add(Editor(4001, "Addictions"), Editor(4101, "Addictions"));
                Add(Editor(1008, "RadAway"), Editor(1108, "You are addicted to RadAway."));
            }
        }
        else
        {
            _folderHeading.Text = "KILLS";
            foreach (var kill in _presentation?.Kills ?? Array.Empty<CharacterKillEntry>())
            {
                Add(kill.Name, $"Você derrotou {kill.Count} criatura(s) deste tipo.", CardFor("folder", "kills"));
                var label = new Label { Text = kill.Count.ToString(), Size = new(30, 11), HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
                ClassicUiFonts.Apply(label); label.AddThemeColorOverride("font_color", SheetGreen);
                _killCountOverlay.AddChild(label); _killCountLabels.Add(label); _killCountValues.Add(kill.Count);
            }
            if (_folderList.ItemCount == 0) Add("Nenhuma morte registrada", Editor(129, "Você ainda não derrotou nenhuma criatura."));
        }
    }
    private void SelectFolderEntry(int index)
    {
        if (index < 0 || index >= _folderEntries.Count) return;
        _selectedCondition = _selectedDerived = -1; ApplyInfoSelectionHighlight();
        _showingSkill = false; var item = _folderEntries[index];
        _cardTitle.Text = item.Title; _cardFormula.Text = ""; _cardDescription.Text = item.Description; SetCard(item.Card);
    }
    private void SetCard(string? id)
    {
        _cardArt.Visible = id != null && ClassicInterfaceAssets.AssetIds.Contains(id, StringComparer.OrdinalIgnoreCase);
        _cardArt.Texture = _cardArt.Visible ? ClassicInterfaceAssets.GetAsset(id!).Texture : null;
        if (_cardArt.Visible)
        {
            _cardArt.SetMeta("asset_id", id!);
            _cardArt.SetMeta("frame_asset_id", ClassicInterfaceAssets.Metadata(id!).GetProperty("directions")[0].GetProperty("frames")[0].GetProperty("image").GetProperty("stableId").GetString()!);
            _cardArt.SetMeta("binding_source", "res://ui/classic-cards/bindings.json");
        }
        else
        {
            if (_cardArt.HasMeta("asset_id")) _cardArt.RemoveMeta("asset_id");
            if (_cardArt.HasMeta("frame_asset_id")) _cardArt.RemoveMeta("frame_asset_id");
        }
        _cardDescription.Size = new(_cardArt.Visible ? 132 : 270, 119);
    }
    private static string? CardFor(string family, string index)
    {
        if (_cardBindings.ValueKind == JsonValueKind.Undefined)
        {
            using var document = JsonDocument.Parse(FileAccess.GetFileAsString("res://ui/classic-cards/bindings.json"));
            _cardBindings = document.RootElement.GetProperty("families").Clone();
        }
        return _cardBindings.TryGetProperty(family, out var group) && group.TryGetProperty(index, out var id) ? id.GetString() : null;
    }
    private void CopySheet()
    {
        if (_spending == null || _texts == null) return;
        string text = _header.Text + "\n\n" + string.Join("\n", Enumerable.Range(0, CharacterSkill.Count).Select(SkillText)) + "\n\n" + FolderText;
        DisplayServer.ClipboardSet(text); _message.Text = "Ficha copiada como texto.";
    }
    public override void _Process(double delta)
    {
        if (_folder != "kills" || !Visible) return;
        for (int i = 0; i < _killCountLabels.Count; i++)
        {
            Rect2 item = _folderList.GetItemRect(i); float y = item.Position.Y - (float)_folderList.GetVScrollBar().Value;
            _killCountLabels[i].Position = new(252, y); _killCountLabels[i].Size = new(30, item.Size.Y);
        }
    }
    private void AddPortrait()
    {
        var source = ClassicInterfaceAssets.Get("character");
        Rect2 nativeFrame = new(174, 35, 154, 126); Vector2 ratio = source.Texture.GetSize() / source.NativeSize;
        var atlas = new AtlasTexture { Atlas = source.Texture, Region = new(nativeFrame.Position * ratio, nativeFrame.Size * ratio), FilterClip = true };
        var frame = new NinePatchRect { Name = "CharacterPortraitFrame", Texture = atlas, Position = new(334, 39),
            Size = new Vector2(82, 164) * ratio, Scale = Vector2.One / ratio,
            PatchMarginLeft = (int)(8 * ratio.X), PatchMarginRight = (int)(8 * ratio.X),
            PatchMarginTop = (int)(8 * ratio.Y), PatchMarginBottom = (int)(8 * ratio.Y),
            MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        frame.SetMeta("asset_id", source.StableId); frame.SetMeta("native_region", nativeFrame);
        frame.SetMeta("frame_asset_id", ClassicInterfaceAssets.Metadata(source.StableId).GetProperty("directions")[0].GetProperty("frames")[0].GetProperty("image").GetProperty("stableId").GetString()!);
        _classic.AddChild(frame);
        CharacterModelPreview.AddSideAndMini(_classic, "CharacterPortrait", new(342, 48));
    }
}
