using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private async Task CheckCharacterCreation()
    {
        _checkingNavigation = true;
        try
        {
            ResetWalker();
            if (_premadeChoices.Count != 3 || !_premadeChoices.Select(p => p.Character.Name).SequenceEqual(new[] { "Narg", "Mingan", "Chitsa" }))
                throw new InvalidDataException("The three original premade characters were not loaded in the original order.");
            using var key = new InputEventKey { Pressed = true, PhysicalKeycode = Key.N };
            _UnhandledInput(key);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CharacterSelectionWindow selection = _characterSelection ?? throw new InvalidDataException("N did not open the premade selection page.");
            selection.Select(0);
            if (selection.Selected?.Character.Name != "Narg" || !selection.PortraitAvailable || !selection.SummaryText.Contains("44/44")
                || !selection.SummaryText.Contains("Heavy Handed") || !selection.SummaryText.Contains("Gifted")
                || !selection.SummaryText.Contains("Melee Weapons* 64%") || !selection.StoryText.Contains("NARG'S STORY", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Narg's selection portrait, sheet or biography differs: " + selection.SummaryText);
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "character-selection.png"));
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "character-premade.png"));
            selection.Select(2);
            if (!selection.SummaryText.Contains("Speech* 70%") || !selection.SummaryText.Contains("Sex Appeal")) throw new InvalidDataException("Chitsa's selection sheet differs.");
            var staleTake = selection.TakeRequested!;
            selection.Modify();
            CharacterCreationWindow modified = _characterWindow ?? throw new InvalidDataException("MODIFY did not open the existing editor.");
            if (_characterSelection != null || modified.Selected?.Name != "Chitsa" || _campaign!.Character != PlayerCharacter.Neutral)
                throw new InvalidDataException("MODIFY changed the game or lost its selected premade.");
            staleTake(_premadeChoices[0].Character);
            if (_characterWindow != modified || _campaign.Character != PlayerCharacter.Neutral) throw new InvalidDataException("Old TAKE callback replaced a modification draft.");
            var staleStart = modified.StartRequested!;
            modified.EmitSignal(AcceptDialog.SignalName.Canceled);
            if (_characterWindow != null || _characterSelection?.Visible != true || _campaign.Character != PlayerCharacter.Neutral)
                throw new InvalidDataException("Editor CANCEL did not return to selection without starting a game.");
            staleStart(_premadeChoices[0].Character);
            if (_characterSelection == null || _campaign.Character != PlayerCharacter.Neutral) throw new InvalidDataException("Old editor confirmation started a game after BACK.");
            _characterSelection.Create();
            CharacterCreationWindow window = _characterWindow ?? throw new InvalidDataException("CREATE CHARACTER did not open a blank editor.");
            // Creation: the editor refuses to start until 40 points, 3 tags and a name; extra traits and tags are greyed out.
            if (window.CanStart || !window.ProblemText.Contains("nome")) throw new InvalidDataException("A nameless character could start: " + window.ProblemText);
            window.SetCharacterName("Teste");
            ((BaseButton)window.FindChild("ClassicSpecialPlus0", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            if (((SpinBox)window.FindChild("Special0", true, false)).Value != 6) throw new InvalidDataException("Native SPECIAL plus did not update the existing editor.");
            ((BaseButton)window.FindChild("ClassicSpecialMinus0", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            if (window.CanStart || !window.ProblemText.Contains("ponto")) throw new InvalidDataException("Unspent points were accepted: " + window.ProblemText);
            window.SetSpecial(5, 10);
            window.SetTrait(CharacterTrait.SmallFrame, true); window.SetTrait(CharacterTrait.Finesse, true);
            if (window.TraitEnabled(CharacterTrait.Gifted)) throw new InvalidDataException("A third trait was offered.");
            // OPTIONAL TRAITS: the right column's names (drawn apart from their buttons) look and click like the left column's.
            {
                T Node<T>(string name) where T : Node => window.FindChild(name, true, false) as T ?? throw new InvalidDataException($"Missing creation node {name}.");
                window.SetTrait(CharacterTrait.Finesse, false);
                Node<BaseButton>($"CreationTraitDescription{(int)CharacterTrait.ChemResistant}").EmitSignal(BaseButton.SignalName.Pressed);
                CheckBox smallFrame = Node<CheckBox>($"Trait{(int)CharacterTrait.SmallFrame}"), kamikaze = Node<CheckBox>($"Trait{(int)CharacterTrait.Kamikaze}");
                if (!Node<CheckBox>($"Trait{(int)CharacterTrait.ChemResistant}").ButtonPressed)
                    throw new InvalidDataException("Clicking a right-column trait name did not select it, as a left-column name does.");
                Color chosen = Node<Label>($"CreationTraitName{(int)CharacterTrait.ChemResistant}").GetThemeColor("font_color");
                Color unavailable = Node<Label>($"CreationTraitName{(int)CharacterTrait.Gifted}").GetThemeColor("font_color");
                if (chosen != smallFrame.GetThemeColor("font_pressed_color") || !kamikaze.Disabled || unavailable != kamikaze.GetThemeColor("font_disabled_color"))
                    throw new InvalidDataException($"Right-column trait names do not match the left column (chosen {chosen} vs {smallFrame.GetThemeColor("font_pressed_color")}, "
                        + $"unavailable {unavailable} vs {kamikaze.GetThemeColor("font_disabled_color")}).");
                window.SetTrait(CharacterTrait.ChemResistant, false); window.SetTrait(CharacterTrait.Finesse, true);
            }
            window.SetTag(CharacterSkill.Lockpick, true); window.SetTag(CharacterSkill.Sneak, true);
            if (window.CanStart || !window.ProblemText.Contains("3")) throw new InvalidDataException("Two tags were accepted.");
            window.SetTag(CharacterSkill.Speech, true);
            if (window.TagEnabled(CharacterSkill.Steal) || !window.CanStart || window.Selected is not { Kind: CharacterKind.Created } created)
                throw new InvalidDataException("The complete character could not start: " + window.ProblemText);
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "character-create.png"));
            window.EmitSignal(AcceptDialog.SignalName.Confirmed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_characterWindow != null || _campaign!.Character != created || _campaign.Experience != 0 || _campaign.CarryCapacity != created.CarryWeight
                || _skills.Character.Lockpick != created.Skill(CharacterSkill.Lockpick) || _skills.Character.Lockpick != 10 + 5 + 10 + 20
                || _campaign.Location.Hex != _map!.Prefix.Header.EnteringTile)
                throw new InvalidDataException("Starting did not reset the world with the created character.");
            // The checkpoint keeps who plays.
            SaveCheckpoint(); var saved = WorldCheckpoint(); ResetWalker(); LoadCheckpoint();
            if (saved.Version != 14 || saved.Character is not { Kind: CharacterKind.Created, Name: "Teste" } || _campaign.Character.Name != "Teste"
                || _skills.Character.Lockpick != created.Skill(CharacterSkill.Lockpick))
                throw new InvalidDataException("Checkpoint v13 lost the created character.");
            // Narg: original sheet in the world; without a Speech tag the Temple dialogue explains the duel it would take.
            OpenCharacterWindow(); _characterSelection!.Select(0); _characterSelection.Take();
            if (_campaign.Character.Name != "Narg" || _campaign.MaxHitPoints != 44 || _campaign.CarryCapacity != 250 || _campaign.Character.QualifiesForTempleSpeech)
                throw new InvalidDataException("Narg did not start with his original sheet.");
            DerivedCombatStats narg = DerivedCombatStats.ForPlayer(_campaign.Character, _campaign.Level);
            if (narg.MaxActionPoints != 9 || narg.MeleeDamage != 8 || narg.Skill(DerivedCombatStats.MeleeWeapons) != 64) throw new InvalidDataException("Narg's combat stats differ.");
            // Back to the profile every other check uses.
            StartWithCharacter(PlayerCharacter.Neutral); // Internal test fixture; the neutral profile is not a selectable premade.
            if (_campaign.Character != PlayerCharacter.Neutral || _skills.Character.Lockpick != 20) throw new InvalidDataException("The neutral profile did not return.");
            foreach (WorldArea area in _campaign.Areas) MapLayoutWriter.Verify(area.Map);
            ResetWalker();
            GD.Print("CHARACTER_CREATION_OK: separate premade selection and creation pages; original GCD/biographies, FO4 Narg portrait, TAKE/MODIFY/CREATE/BACK and stale callback guards; editor limits (40 points, 2 traits, 3 tags), created v14 checkpoint, Narg original sheet and Speech gate, neutral test fixture restored; source bytes verified.");
        }
        finally { CloseCharacterWindow(); _checkingNavigation = false; }
    }
    private WorldCheckpoint WorldCheckpoint() => CheckpointFile.Read(CheckpointPath);
}
