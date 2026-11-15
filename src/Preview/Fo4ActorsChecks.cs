using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _fo4ActorsTest;
    private async Task CheckFo4Actors()
    {
        bool checking = _checkingNavigation, inspection = _hud.InspectionVisible, walking = _walkMode; _checkingNavigation = true;
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? fileBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        void Assert(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
        void Rig(ActorRig rig, string filename)
        {
            Assert(rig.Spec.Path.EndsWith(filename, StringComparison.Ordinal), "Wrong world human source: " + rig.Spec.Path);
            var skeleton = rig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            Assert(skeleton?.GetBoneCount() == 144 && rig.Spears?.Count == 4, filename + " is missing its FO4 skeleton / spear attachments.");
            foreach (string clip in new[] { "Idle", "Combat_Spear_Idle", "Combat_Spear_Idle_L", "Walk_Spear", "Walk_Spear_L", "Equip_Spear", "Equip_Spear_L", "Unequip_Spear", "Unequip_Spear_L", "Attack_Spear_1", "Attack_Spear_1_L" })
                Assert(rig.Player?.HasAnimation(clip) == true, filename + " is missing " + clip);
            Assert(rig.Events.ContainsKey("Equip_Spear_L") && rig.Events.ContainsKey("Unequip_Spear"), filename + " is missing AttachHand/AttachBack metadata.");
        }
        try
        {
            foreach (var (path, hash) in new[] {
                ("res://Assets/Characters/Narg.glb", "206A9487693FA8D0478BA40A1035AB7F79D3C2229EE534955D90E01F54AED431"),
                ("res://Assets/Characters/Mingan.glb", "6FF4007D42AA071C8AFDEEED13CCD6CEA5D207BDBBECB57ABF05F3BCC2660783"),
                ("res://Assets/Characters/Chitsa.glb", "BFA95EA667742C4F98B0F6CA11DF7BB608F0AB6D16707112E23634F199226BCC"),
                ("res://Assets/Characters/Cameron.glb", "BF880B49D4ED1D0524F3A80368AB1B802DF9E0DE28145B94B2D3011CC8112BCE") })
                Assert(Convert.ToHexString(SHA256.HashData(Godot.FileAccess.GetFileAsBytes(path))) == hash, "World model differs from approved Claude source: " + path);
            var created = PlayerCharacter.Create("Inicial", Special.From(new[] { 5, 5, 5, 5, 5, 10, 5 }), Array.Empty<CharacterTrait>(),
                new[] { CharacterSkill.SmallGuns, CharacterSkill.Lockpick, CharacterSkill.Speech }, 25, 0);
            foreach (var character in _premadeChoices.Select(p => p.Character).Append(created).Append(PlayerCharacter.Neutral))
            {
                StartWithCharacter(character);
                Assert(_campaign.CarriedCount == 1 && _campaign.Carried.Single() is { Quantity: 1 } item && item.Source.Header.Pid == WorldSession.StartingSpearPid
                    && _campaign.IsStartingItem(item) && _campaign.PlayerWeapon().Pid != WorldSession.StartingSpearPid,
                    character.Name + " did not receive exactly one carried, unwielded starting spear.");
                Assert(_playerRig != null, "Player's world model is missing.");
                string file = Path.GetFileName(CharacterAppearanceCatalog.For(character).Model!); Rig(_playerRig!, file);
                SaveCheckpoint(); StartWithCharacter(PlayerCharacter.Neutral); LoadCheckpoint();
                Assert(_campaign.Character.Premade == character.Premade && _campaign.Character.Name == character.Name
                    && _campaign.Carried.Count(_campaign.IsStartingItem) == 1, "Save/load changed the playable identity or duplicated its starting spear.");
                Rig(_playerRig!, file);
                if (character.Kind == CharacterKind.Premade)
                {
                    _focus = _walkerNode!.Position; _camera.Size = 3.2f; UpdateCamera();
                    if (_capture != null) await CaptureFo4Actor(Path.ChangeExtension(_capture, "fo4-" + character.Name.ToLowerInvariant() + ".png"));
                    await CheckSpearHands();
                }
            }
            GD.Print("STARTING_SPEAR_ALL_CHARACTERS_OK: Narg, Mingan, Chitsa, created character and neutral each start with one carried PID 7 spear, unwielded.");
            GD.Print("FO4_PLAYABLE_MODELS_OK: original GCD identities select Narg, Mingan and Chitsa world models and both-handed spear clips; created/neutral retain the provisional default.");
            ChangeElevation(2);
            var cameron = _creatureModels.Single(p => p.Value.Spec.Path.EndsWith("Cameron.glb", StringComparison.Ordinal)).Value;
            Rig(cameron, "Cameron.glb");
            _focus = cameron.Node.Position; _camera.Size = 3.2f; UpdateCamera();
            if (_capture != null) await CaptureFo4Actor(Path.ChangeExtension(_capture, "fo4-cameron.png"));
            GD.Print("FO4_HUMAN_MODELS_OK: live Narg/Cameron rigs use approved FO4 GLBs, 144 bones, embedded right/left/back spears, authored clips and attachment event metadata.");
            ChangeElevation(0); ResetWalker(); await CheckSpearHands();
            // Exercise the existing gameplay checks independently of unrelated scenery asset checks.
            _hud.SetInspectionVisible(true);
            if (_walkMode) ToggleWalkMode();
            await CheckCombat(); await CheckCombatLeave(); await CheckHand();
            await CheckCombatBag(); await CheckThrow();
            if (_walkMode) ToggleWalkMode();
            await CheckCheckpoint();
            GD.Print("FO4_ACTORS_TEST_OK");
        }
        finally
        {
            _posingActors = false; _checkingNavigation = checking;
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            _hud.SetInspectionVisible(inspection);
            if (_walkMode != walking) ToggleWalkMode();
            if (fileBefore != null) File.WriteAllBytes(CheckpointPath, fileBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }

    private async Task CaptureFo4Actor(string path)
    {
        // The inspection beacon's billboard covers the head at this close test-camera distance.
        var entryLabels = _world.GetChildren().OfType<Label3D>().Where(l => l.Text == "ENTRADA" && l.Visible).ToArray();
        try { foreach (var label in entryLabels) label.Hide(); await Capture(path); }
        finally { foreach (var label in entryLabels) label.Show(); }
    }
}
