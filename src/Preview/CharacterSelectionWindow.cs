using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>The original premade selection page. Browsing and modifying are drafts until TAKE/DONE.</summary>
public partial class CharacterSelectionWindow : AcceptDialog
{
    private IReadOnlyList<PremadeChoice> _choices = Array.Empty<PremadeChoice>();
    private CharacterTexts? _texts;
    private NativeInterfaceCanvas _native = null!;
    private TextureRect _portrait = null!;
    private Label _missingPortrait = null!, _name = null!;
    private RichTextLabel _summary = null!, _story = null!;
    public int SelectedIndex { get; private set; }
    public PremadeChoice? Selected => _choices.Count == 0 ? null : _choices[SelectedIndex];
    public string SummaryText => _summary.Text;
    public string StoryText => _story.Text;
    public bool PortraitAvailable => _portrait.Texture != null;
    public Action<PlayerCharacter>? TakeRequested, ModifyRequested;
    public Action? CreateRequested;
    public Action<int>? SelectionChanged;

    public override void _Ready()
    {
        Title = "Seleção de personagem"; Borderless = true; Exclusive = true; Transient = true;
        Vector2 viewport = GetTree().Root.GetVisibleRect().Size;
        MinSize = new(Math.Min(Size.X, (int)viewport.X - 40), Math.Min(Size.Y, (int)viewport.Y - 40));
        ClassicInterfaceSkin.Apply(this, "character-selection", new Rect2());
        GetOkButton().Hide();
        _native = new NativeInterfaceCanvas { Name = "CharacterSelectionCanvas", Role = "character-selection" }; AddChild(_native);
        _portrait = new TextureRect { Name = "PremadePortrait", Position = new(27, 31), Size = new(244, 247),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        _native.AddChild(_portrait);
        _missingPortrait = _native.Label("PremadePortraitUnavailable", "Retrato ainda indisponível", new(46, 143, 205, 28), 9);
        _missingPortrait.HorizontalAlignment = HorizontalAlignment.Center;
        _name = _native.Label("PremadeName", "", new(276, 35, 142, 17), 9);
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _summary = _native.Monitor("PremadeSummary", "", new(276, 58, 146, 214), 9);
        _story = _native.Monitor("PremadeStory", "", new(434, 40, 166, 232), 9);
        Plate("PremadeTake", new(69, 313, 125, 34), new(81, 323), "Escolher personagem", Take);
        Plate("PremadeModify", new(418, 313, 190, 34), new(435, 320), "Modificar personagem", Modify);
        Plate("PremadeCreate", new(69, 415, 301, 40), new(80, 425), "Criar personagem", Create);
        Plate("PremadeBack", new(451, 415, 148, 40), new(461, 425), "Voltar", () => EmitSignal(SignalName.Canceled));
        Arrow("PremadePrevious", new(292, 320), "slu", "sld", () => Navigate(-1));
        Arrow("PremadeNext", new(318, 320), "sru", "srd", () => Navigate(1));
        WindowInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
            if (key.PhysicalKeycode == Key.Left) { SetInputAsHandled(); Navigate(-1); }
            else if (key.PhysicalKeycode == Key.Right) { SetInputAsHandled(); Navigate(1); }
        };
    }

    private void Plate(string name, Rect2 rect, Vector2 redPosition, string hint, Action action)
    {
        var button = _native.Hotspot(name, rect, hint, action); button.MoveOnPress = false; button.TintOnPress = false;
        var up = ClassicInterfaceAssets.Get("button.red.normal"); var down = ClassicInterfaceAssets.Get("button.red.pressed");
        var red = new TextureRect { Name = "OriginalRedButton", Texture = up.Texture, Position = redPosition - rect.Position,
            Size = up.NativeSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore };
        red.SetMeta("asset_id", up.StableId); red.SetMeta("pressed_asset_id", down.StableId); button.AddChild(red);
        button.ButtonDown += () => red.Texture = down.Texture; button.ButtonUp += () => red.Texture = up.Texture;
        button.FocusExited += () => red.Texture = up.Texture;
    }
    private void Arrow(string name, Vector2 position, string normal, string pressed, Action action)
    {
        var up = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + normal);
        var down = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/" + pressed);
        var button = new MechanicalHudButton { Name = name, Position = position, Size = up.NativeSize,
            TextureNormal = up.Texture, TexturePressed = down.Texture, IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale, MoveOnPress = false, TintOnPress = false,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        button.SetMeta("asset_id", up.StableId); button.SetMeta("pressed_asset_id", down.StableId);
        _native.AddChild(button); button.Pressed += action;
    }
    public void Configure(IReadOnlyList<PremadeChoice> choices, CharacterTexts texts, PlayerCharacter? current = null)
    {
        _choices = choices; _texts = texts;
        int currentIndex = current?.Kind == CharacterKind.Premade ? choices.ToList().FindIndex(c => c.Character.Premade == current.Premade) : 0;
        Select(Math.Max(0, currentIndex));
    }
    public void Navigate(int delta)
    {
        if (_choices.Count > 0) Select((SelectedIndex + delta % _choices.Count + _choices.Count) % _choices.Count);
    }
    public void Select(int index)
    {
        if (_choices.Count == 0 || index < 0 || index >= _choices.Count || _texts == null) return;
        SelectedIndex = index; var choice = _choices[index]; PlayerCharacter c = choice.Character; var s = c.Effective;
        _name.Text = c.Name; _story.Text = choice.Biography;
        int[] values = s.ToArray();
        var lines = Enumerable.Range(0, 7).Select(i => $"{_texts.Stat(i)} {values[i]:00} {_texts.StatValueDescription(values[i])}").ToList();
        lines.Add(""); lines.Add($"Hit Points {c.BaseMaxHitPoints}/{c.BaseMaxHitPoints}");
        lines.Add($"Armor Class {c.ArmorClass}"); lines.Add($"Action Points {c.MaxActionPoints}"); lines.Add($"Melee Damage {c.MeleeDamage}"); lines.Add("");
        lines.AddRange(c.TaggedSkills.Select(i => $"{_texts.Skill(i)}* {c.Skill(i)}%"));
        lines.AddRange(c.Traits.Select(t => _texts.Trait((int)t)));
        _summary.Text = string.Join("\n", lines);
        var appearance = CharacterAppearanceCatalog.For(c);
        _portrait.Texture = CharacterPresentationAssets.Portrait(appearance.Label);
        Rect2 portraitRect = CharacterPresentationAssets.PortraitRect(c.Name);
        _portrait.Position = portraitRect.Position; _portrait.Size = portraitRect.Size;
        _portrait.StretchMode = TextureRect.StretchModeEnum.Scale;
        _portrait.SetMeta("source_manifest", CharacterPresentationAssets.ManifestPath);
        _portrait.SetMeta("asset_id", appearance.Id);
        _portrait.SetMeta("source_resource", appearance.Portrait ?? "");
        _portrait.SetMeta("native_rect", portraitRect);
        _portrait.Visible = _portrait.Texture != null; _missingPortrait.Visible = _portrait.Texture == null;
        _portrait.SetMeta("character_name", c.Name);
        SelectionChanged?.Invoke(index);
    }
    public void Take() { if (Selected is { } selected) TakeRequested?.Invoke(selected.Character); }
    public void Modify() { if (Selected is { } selected) ModifyRequested?.Invoke(selected.Character); }
    public void Create() => CreateRequested?.Invoke();
}
