using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _customAppearanceTest;
    private async Task CheckCustomAppearances()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? file = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation;
        _checkingNavigation = true;
        void Assert(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
        async Task Frames() { for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void Press(CharacterCreationWindow window, string name) => ((BaseButton)window.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        try
        {
            CheckCharacterAppearanceCatalog();
            using var registry = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://ui/characters/custom-models.json"));
            foreach (var asset in registry.RootElement.GetProperty("presets").EnumerateArray())
            {
                foreach (var pair in new[] { (Path: "model", Hash: "sha256"), (Path: "clips", Hash: "clipsSha256") })
                {
                    using var source = File.OpenRead(ProjectSettings.GlobalizePath(asset.GetProperty(pair.Path).GetString()!));
                    Assert(Convert.ToHexString(SHA256.HashData(source)).Equals(asset.GetProperty(pair.Hash).GetString(), StringComparison.OrdinalIgnoreCase), "A delivered Gemini asset changed.");
                }
            }
            foreach (int sex in new[] { 0, 1 })
            {
                var legacy = PlayerCharacter.Create("Legado", new(5, 5, 5, 5, 5, 10, 5), Array.Empty<CharacterTrait>(), new[] { 0, 3, 14 }, 25, sex);
                OpenCharacterEditor(legacy); await Frames();
                _characterWindow!.SetCharacterName("Legado2");
                Assert(_characterWindow.Selected?.AppearanceId == null && _characterWindow.ModelPreview.AppearanceId == CharacterAppearanceCatalog.Default.Id,
                    "Editing a legacy character silently selected a custom model.");
                CloseCharacterWindow(); await Frames();
            }
            OpenCharacterEditor();
            var window = _characterWindow!;
            window.SetCharacterName("Aparencia"); window.SetSpecial(5, 10);
            foreach (int skill in new[] { CharacterSkill.SmallGuns, CharacterSkill.Lockpick, CharacterSkill.Speech }) window.SetTag(skill, true);
            var gender = (OptionButton)window.FindChild("CharacterGender", true, false);
            await Frames();
            var nextButton = (Control)window.FindChild("AppearanceNext", true, false);
            Vector2 pointer = GetTree().Root.GetScreenTransform().AffineInverse() * (window.GetScreenTransform() * nextButton.GetGlobalRect().GetCenter());
            using (var motion = new InputEventMouseMotion { Position = pointer, GlobalPosition = pointer }) GetTree().Root.PushInput(motion, true);
            await Frames();
            using (var down = new InputEventMouseButton { Position = pointer, GlobalPosition = pointer, ButtonIndex = MouseButton.Left, Pressed = true }) GetTree().Root.PushInput(down, true);
            await Frames();
            using (var up = new InputEventMouseButton { Position = pointer, GlobalPosition = pointer, ButtonIndex = MouseButton.Left, Pressed = false }) GetTree().Root.PushInput(up, true);
            await Frames();
            Assert(window.Selected?.AppearanceId == CharacterAppearanceCatalog.Custom(0)[1].Id, "Native mouse click did not activate the lower model arrow.");
            Press(window, "AppearancePrevious");
            var samples = new List<PlayerCharacter>();
            for (int sex = 0; sex < 2; sex++)
            {
                gender.Select(sex); gender.EmitSignal(OptionButton.SignalName.ItemSelected, sex);
                var choices = CharacterAppearanceCatalog.Custom(sex);
                // Each group starts at index zero, including when gender changed at the wrapped first model.
                for (int i = 0; i < choices.Length; i++)
                {
                    await Frames();
                    Assert(window.Selected?.AppearanceId == choices[i].Id && window.ModelPreview.AppearanceId == choices[i].Id, "Model arrows lost the selected identity at " + choices[i].Id);
                    var owner = window.ModelPreview.MirrorOf ?? window.ModelPreview;
                    var skeleton = owner.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().Single();
                    var animation = owner.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().Single();
                    Assert(CharacterAppearanceIdentity.MatchesGender(choices[i].Id, sex), "Presentation and domain appearance catalogues disagree.");
                    Assert(skeleton.GetBoneCount() == 144 && animation.GetAnimationList().Length == 21
                        && animation.HasAnimation("Walk_Spear_L") && animation.HasAnimation("Equip_Spear") && animation.HasAnimation("Attack_Spear_1_L"), "A custom preview lost its delivered rig/animations: " + choices[i].Id);
                    if (i == 0 || i == choices.Length - 1) samples.Add(window.Selected!);
                    if (i == choices.Length - 1 && _capture != null)
                    {
                        await CheckCharacterModelPreview(window.ModelPreview, sex == 0 ? "custom-male-editor" : "custom-female-editor");
                    }
                    Press(window, "AppearanceNext");
                    // Release transient scene wrappers during this exhaustive asset check.
                    if (i % 5 == 4) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                }
                Assert(window.ModelPreview.AppearanceId == choices[0].Id, "Next did not wrap after model fifteen.");
                Press(window, "AppearancePrevious"); Assert(window.ModelPreview.AppearanceId == choices[^1].Id, "Previous did not wrap to model fifteen.");
                Press(window, "AppearanceNext");
            }
            // Gender preserves the position and switches to the matching model group.
            Press(window, "AppearanceNext");
            gender.Select(0); gender.EmitSignal(OptionButton.SignalName.ItemSelected, 0);
            Assert(window.Selected?.AppearanceId == CharacterAppearanceCatalog.Custom(0)[1].Id, "Gender change lost model position.");
            window.EmitSignal(AcceptDialog.SignalName.Canceled);
            CloseCharacterWindow(); await Frames();
            Assert(CheckpointFile.Encode(baseline).SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))), "Editor browsing changed the active game.");
            GD.Print("CUSTOM_APPEARANCE_SELECTION_OK: 30 rendered rigs, 144 bones/21 clips each, next/previous wrap, gender position, interactive expansion and rotation; canceled draft leaves world unchanged.");
            foreach (var character in samples)
            {
                OpenCharacterEditor(character); await Frames();
                Assert(_characterWindow!.Selected?.AppearanceId == character.AppearanceId, "Reopening the editor lost appearance.");
                _characterWindow.EmitSignal(AcceptDialog.SignalName.Confirmed); await Frames();
                var appearance = CharacterAppearanceCatalog.For(character);
                Assert(_campaign.Character.AppearanceId == appearance.Id && _playerRig?.Spec.Path == appearance.Model, "Confirmed selection did not reach the world actor.");
                Assert(_campaign.Carried.Count(_campaign.IsStartingItem) == 1 && _campaign.Carried.Single(_campaign.IsStartingItem).Quantity == 1, "A custom character lost or duplicated its starting spear.");
                SaveCheckpoint(); StartWithCharacter(PlayerCharacter.Neutral); LoadCheckpoint(); await Frames();
                Assert(_campaign.Character.AppearanceId == appearance.Id && _playerRig?.Spec.Path == appearance.Model, "Save/load changed custom world appearance.");
                if (character == samples[1] || character == samples[^1])
                {
                    await CheckSpearHands();
                    _focus = _walkerNode!.Position; _camera.Size = 3.2f; UpdateCamera();
                    if (_capture != null) await CaptureFo4Actor(Path.ChangeExtension(_capture, character.Gender == 0 ? "custom-male-world.png" : "custom-female-world.png"));
                }
            }
            GD.Print("CUSTOM_APPEARANCE_WORLD_OK: first/last male and female presets confirmed through creation, initial spear, live actor and save/load; both hands exercise spear clips for last male/female.");
            GD.Print("CUSTOM_APPEARANCE_TEST_OK");
        }
        finally
        {
            CloseCharacterWindow(); _checkingNavigation = checking;
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (file != null) File.WriteAllBytes(CheckpointPath, file); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
