using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// New game with a character: the premade GCDs of the original (Narg, Mingan, Chitsa, in the order of the original
/// selection screen), a character built with the editor rules or the neutral test profile. Starting resets the world.
/// </summary>
public partial class TemplePreview
{
    private static readonly string[] PremadeFiles = { "combat", "stealth", "diplomat" };
    private CharacterCreationWindow? _characterWindow;
    private CharacterSelectionWindow? _characterSelection;
    private int _characterSelectionIndex = -1;
    private IReadOnlyList<PremadeChoice> _premadeChoices = Array.Empty<PremadeChoice>();
    private CharacterTexts? _characterTexts;
    private Func<string, CharacterFile>? _premadeSource;

    private void LoadCharacters(GameData data)
    {
        _premadeSource = path => CharacterFile.Read(data.Read(path));
        var choices = new List<PremadeChoice>();
        foreach (string name in PremadeFiles)
            try
            {
                // The .bio text is hard-wrapped for the narrow original box: rejoin each paragraph.
                string bio = string.Join("\n\n", Encoding.Latin1.GetString(data.Read($"premade/{name}.bio").Bytes).Replace("\r", "")
                    .Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(p => string.Join(" ", p.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))));
                choices.Add(new PremadeChoice(PlayerCharacter.FromPremade(_premadeSource($"premade/{name}.gcd")), bio));
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            { GD.Print($"PREMADE_UNAVAILABLE: {name}: {error.Message}"); }
        _premadeChoices = choices;
        string language = _objectText?.Language ?? "english";
        Func<int, string> Lookup(string file, int offset, Func<int, string> fallback)
        {
            try
            {
                MessageTextFile messages = MessageTextFile.Read(data.Read($"text/{language}/game/{file}.msg"));
                return id => messages.Entries.TryGetValue(offset + id, out MessageText? row) && !string.IsNullOrWhiteSpace(row.Text) ? row.Text : fallback(id);
            }
            catch (Exception error) when (error is IOException or InvalidDataException) { GD.Print($"CHARACTER_TEXT_UNAVAILABLE: {file}: {error.Message}"); return fallback; }
        }
        _characterTexts = new CharacterTexts(Lookup("stat", 100, i => $"Atributo {i}"), Lookup("trait", 100, i => ((CharacterTrait)i).ToString()),
            Lookup("trait", 200, _ => ""), Lookup("skill", 100, i => $"Perícia {i}"), Lookup("skill", 200, _ => ""))
            { Perk = Lookup("perk", 101, i => $"Perk {i}"), PerkDescription = Lookup("perk", 1101, _ => ""),
              Editor = Lookup("editor", 0, _ => ""), StatDescription = Lookup("stat", 200, _ => ""),
              StatValueDescription = Lookup("stat", 300, _ => ""), PcStatDescription = Lookup("stat", 500, _ => "") };
    }

    private void CloseCharacterEditor()
    { if (_characterWindow != null) { _characterWindow.Hide(); _characterWindow.QueueFree(); _characterWindow = null; } }
    private void CloseCharacterSelection()
    { if (_characterSelection != null) { _characterSelection.Hide(); _characterSelection.QueueFree(); _characterSelection = null; } }
    private void CloseCharacterWindow() { CloseCharacterEditor(); CloseCharacterSelection(); }

    private void OpenCharacterWindow()
    {
        if (_characterWindow?.Visible == true || _characterSelection?.Visible == true) { CloseCharacterWindow(); return; }
        if (_campaign == null || _characterTexts == null) return;
        CloseModularWindow(); CloseBarrierEffectReview(); CloseUseClock(); CloseExplosivePreparation(); CloseInventory(); CloseLoot(); CloseBag(); ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new CharacterSelectionWindow { Name = "CharacterSelectionWindow", Size = new(960, 720), Theme = _hud.GetChild<Control>(0).Theme };
        _characterSelection = dialog; _hud.AddChild(dialog);
        dialog.Canceled += () => { if (_characterSelection == dialog) CloseCharacterSelection(); };
        dialog.CloseRequested += () => { if (_characterSelection == dialog) CloseCharacterSelection(); };
        Guid token = _campaign.SessionToken;
        bool Current() => _characterSelection == dialog && _campaign?.SessionToken == token;
        dialog.TakeRequested = character => { if (Current()) StartWithCharacter(character); };
        dialog.ModifyRequested = character => { if (Current()) { CloseCharacterSelection(); OpenCharacterEditor(character); } };
        dialog.CreateRequested = () => { if (Current()) { CloseCharacterSelection(); OpenCharacterEditor(); } };
        dialog.SelectionChanged = index => { if (Current()) _characterSelectionIndex = index; };
        int remembered = _characterSelectionIndex;
        dialog.Configure(_premadeChoices, _characterTexts, _campaign.Character);
        if (remembered >= 0) dialog.Select(Math.Clamp(remembered, 0, Math.Max(0, _premadeChoices.Count - 1)));
        PopupAboveHud(dialog, new Vector2(640, 480), 1.55f);
    }

    private void OpenCharacterEditor(PlayerCharacter? seed = null)
    {
        if (_campaign == null || _characterTexts == null) return;
        CloseCharacterWindow(); GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new CharacterCreationWindow { Size = new Vector2I(960, 720), Theme = _hud.GetChild<Control>(0).Theme };
        _characterWindow = dialog; _hud.AddChild(dialog);
        Guid token = _campaign.SessionToken;
        void Back()
        {
            if (_characterWindow != dialog || _campaign?.SessionToken != token) return;
            CloseCharacterEditor(); OpenCharacterWindow();
        }
        dialog.Canceled += Back; dialog.CloseRequested += Back;
        dialog.StartRequested = character => { if (_characterWindow == dialog && _campaign?.SessionToken == token) StartWithCharacter(character); };
        dialog.Configure(_premadeChoices, _characterTexts, _campaign.Character);
        if (seed == null) dialog.BeginCreation(); else dialog.EditCharacter(seed);
        PopupAboveHud(dialog, new Vector2(640, 480), 1.55f);
    }

    private void StartWithCharacter(PlayerCharacter character)
    {
        if (_campaign == null) return;
        CloseModularWindow(); CloseCharacterWindow(); DiscardCombat(); SetCameraFollow(false);
        _campaign.StartNewGame(character); BindCharacter(); BindCurrentArea();
        ChangeElevation(_travel!.Location.Elevation); FocusEntry();
        NavigationStatus($"Novo jogo com {character.Name} · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP · F6 para salvar");
        GD.Print($"CHARACTER_STARTED: {character.Name} ({character.Kind})");
    }

    // The lockpick resolver and the HUD follow the character of the current world.
    private void BindCharacter()
    {
        if (_campaign == null) return;
        _skills = new PreviewSkillResolver(PrototypeCharacter.From(_campaign.Sheet));
        RefreshDoorAction();
    }

    private SkillSheetWindow? _skillSheet;

    private void CloseSkillSheet() { if (_skillSheet != null) { _skillSheet.Hide(); _skillSheet.QueueFree(); _skillSheet = null; } }

    /// <summary>H: the sheet of the character in play, with level-up skill points to spend.</summary>
    private void OpenSkillSheet()
    {
        if (_skillSheet?.Visible == true) { CloseSkillSheet(); return; }
        if (_campaign == null || _characterTexts == null || CombatRefuses("a ficha (a luta fixa a ficha até acabar)")) return;
        CloseBarrierEffectReview(); CloseUseClock(); CloseExplosivePreparation(); CloseInventory(); CloseLoot(); CloseBag(); ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new SkillSheetWindow { Size = new Vector2I(960, 720), Theme = _hud.GetChild<Control>(0).Theme };
        _skillSheet = dialog; _hud.AddChild(dialog);
        dialog.Canceled += CloseSkillSheet; dialog.CloseRequested += CloseSkillSheet;
        dialog.DoneRequested = spending => { if (_skillSheet == dialog) CommitSkillSheet(spending); };
        PlayerCharacter c = _campaign.Sheet; Special e = c.Effective;
        int next = _campaign.Level < CharacterProgression.MaxLevel ? CharacterProgression.ExperienceForLevel(_campaign.Level + 1) : 0;
        dialog.Configure(_campaign.BeginSkillSpending(), _characterTexts,
            $"{(c.Kind == CharacterKind.TestNeutral ? "Perfil de teste" : c.Name)} · Nível {_campaign.Level} · XP {_campaign.Experience}{(next > 0 ? $" (próximo nível em {next})" : "")} · HP {_campaign.HitPoints}/{_campaign.MaxHitPoints}\n"
            + string.Join("  ", Enumerable.Range(0, 7).Select(i => $"{_characterTexts.Stat(i)} {e.ToArray()[i]}"))
            + $"\nPor nível: +{c.HitPointsPerLevel} HP e +{c.SkillPointsPerLevel} pontos de perícia (o total guardado não passa de {CharacterProgression.MaxUnspentSkillPoints})",
            new CharacterSheetPresentation(_campaign.Level, _campaign.Experience, _campaign.HitPoints, _campaign.MaxHitPoints,
                _campaign.Poison.Active, _campaign.PlayerCrippled, _campaign.ArroyoGlobals?.Karma, _campaign.ArroyoGlobals?.ArroyoReputation,
                _campaign.PlayerStats(), _campaign.Defeated.GroupBy(d => d.Pid).Select(group =>
                {
                    var prototype = _campaign.Areas.SelectMany(a => a.Map.Prototypes).FirstOrDefault(p => p.Pid == group.Key);
                    string name = prototype == null ? $"PID {group.Key:X8}" : _objectText?.Resolve(prototype)?.Name ?? $"PID {group.Key:X8}";
                    return new CharacterKillEntry(name, group.Count());
                }).OrderBy(k => k.Name).ToArray(), _campaign.Radiation, _campaign.RadAwayAddicted), ResolvePlayerOutfitKind());
        PopupAboveHud(dialog, new Vector2(640, 480), 1.55f);
    }

    private void CommitSkillSheet(SkillSpending spending)
    {
        SkillCommitStatus status = _campaign!.CommitSkillSpending(spending);
        CloseSkillSheet();
        if (status == SkillCommitStatus.Ready) BindCharacter();
        NavigationStatus(status switch
        {
            SkillCommitStatus.Ready => $"Ficha atualizada · {_campaign.UnspentSkillPoints} ponto(s) de perícia sobrando · K para salvar",
            SkillCommitStatus.Unchanged => "Ficha sem mudanças",
            SkillCommitStatus.InCombat => "A ficha não muda durante a luta",
            _ => "A ficha mudou desde que abriu; abra de novo"
        });
        RefreshDoorAction();
    }

    private string CharacterLine()
    {
        if (_campaign == null) return "";
        PlayerCharacter c = _campaign.Sheet; Special e = c.Effective;
        string profile = c.Kind == CharacterKind.TestNeutral ? "Perfil de teste" : c.Name;
        return $"{profile} · FOR {e.Strength} PER {e.Perception} RES {e.Endurance} CAR {e.Charisma} INT {e.Intelligence} AGI {e.Agility} SOR {e.Luck}"
            + $" · Arrombamento {_skills.Character.Lockpick}";
    }
}
