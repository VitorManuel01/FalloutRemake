using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _coverWallCampaignTest;

    private async Task CheckTempleWallCampaign()
    {
        if (_campaign is not { CurrentMap: 3 } original || _mapCatalog == null || _directory == null)
            throw new InvalidDataException("Wall campaign QA requires the Temple and original data.");
        var catalog = _mapCatalog;
        string mapHash = original.Current.Map.Source.Sha256;
        var wall = ValidatedWallFor(mapHash) ?? throw new InvalidDataException("Wall campaign QA requires an audited MAP build.");
        bool rpu = mapHash == TempleBarrierEffectProposal.RpuMapHash;
        var (from, target, exposedFrom, exposedTarget, foeOffset) = rpu ? (15517, 17310, 15718, 17310, 337612) : (12273, 12870, 13070, 12671, 154736);
        string wallKey = FormattableString.Invariant($"{mapHash}:{wall.Offset}");
        string foeKey = original.Current.Map.ObjectLayers.Single(layer => layer.Elevation == wall.Elevation).Objects
            .Single(obj => obj.Offset == foeOffset).Key;
        var loadout = ReadTallAuditLoadout(new GameData(_directory));
        var choice = (CheckButton)_hud.FindChild("DirectionalCoverAction", true, false);
        var originalLocation = original.Location;
        var previousPreference = _combatPreferences;
        var previousWeapon = _combatWeapon;
        bool checkingNavigation = _checkingNavigation;
        string settingsPath = CombatPreferencesPath, checkpointPath = CheckpointPath;
        byte[]? settingsBackup = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        byte[]? checkpointBackup = File.Exists(checkpointPath) ? File.ReadAllBytes(checkpointPath) : null;
        _checkingNavigation = true;
        _checkingCombatPreferences = true;

        async Task<ToHitBreakdown> Shot(int shooterHex, int targetHex, CoverKind expected)
        {
            var world = _campaign!;
            world.Current.Travel.Arrive(new ActorLocation(3, wall.Elevation, shooterHex, 0));
            BuildWorld();
            var random = new CoverHudRandom();
            _combatWeapon = NamedWeapon(loadout.Weapon);
            _combat = world.BeginCombat(new(world.Location, new[] { foeKey }, "player", new HashSet<string> { foeKey }), loadout.Weapon, random);
            var fight = _combat;
            var player = fight.Get("player");
            player.Stats = player.Stats with { CombatSkills = loadout.Stats.CombatSkills };
            var foe = fight.Get(foeKey);
            foe.Hex = targetHex;
            var body = _bodies[foeKey];
            body.Position = CombatPoint(foe, foe.Hex);
            _walkerNode!.Position = CombatPoint(player, player.Hex);
            OpenCombatView("Ensaio de cobertura de parede no Templo");
            RefreshCoverChoice();
            _focus = body.Position;
            _camera.Size = 10;
            UpdateCamera();

            int ap = player.ActionPoints, rounds = player.Weapon.Rounds, calls = random.Calls;
            var preview = fight.Preview(CombatActionProposal.Attack(player.Id, foe.Id));
            var cover = fight.CoverAt(player, foe);
            if (preview.Status != CombatActionStatus.Ready || preview.ToHit is not { } hit || hit.Cover != expected || cover.Kind != expected
                || cover.Sources.Contains(wallKey) != (expected == CoverKind.Corner) || !choice.Disabled || preview.ActionPointCost != 5
                || random.Calls != calls || player.ActionPoints != ap || player.Weapon.Rounds != rounds)
                throw new InvalidDataException($"Campaign wall preview at {shooterHex}->{targetHex} differs: {preview.Status}/{preview.ToHit?.Cover}, expected {expected}.");
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Vector2 screen = _camera.UnprojectPosition(body.GlobalPosition);
            if (EnemyAtScreen(screen)?.Id != foeKey) throw new InvalidDataException("Wall campaign HUD could not pick its staged MAP critter.");
            CombatHoverAtScreen(screen);
            string hud = _hud.CombatPreviewText;
            if (!hud.Contains($"{hit.Chance}%") || !hud.Contains($"{preview.ActionPointCost} AP")
                || hud.Contains("quina", StringComparison.Ordinal) != (expected == CoverKind.Corner))
                throw new InvalidDataException("Wall campaign HUD did not show the predicted cover, chance and AP: " + hud);
            CombatClickAtScreen(screen);
            if (fight.Log.OfType<AttackResolved>().SingleOrDefault()?.Chance != hit.Chance
                || fight.Log.OfType<AmmoSpent>().SingleOrDefault() is not { Rounds: 1 } spent || spent.Left != rounds - 1
                || player.ActionPoints != ap - preview.ActionPointCost || player.Weapon.Rounds != rounds - 1 || random.Calls <= calls)
                throw new InvalidDataException("Wall campaign click did not execute the HUD's predicted shot and resource costs.");
            DiscardCombat();
            return hit;
        }

        try
        {
            if (original.DirectionalCoverEnabled || choice.ButtonPressed)
                throw new InvalidDataException("Wall campaign coverage must default off.");
            original.Current.Travel.Arrive(new ActorLocation(3, wall.Elevation, from, 0));
            ChangeElevation(wall.Elevation);
            var classic = await Shot(from, target, CoverKind.None);
            choice.EmitSignal(BaseButton.SignalName.Toggled, true);
            if (!original.DirectionalCoverEnabled || !choice.ButtonPressed || _validatedTempleWallSource?.SourceKey != wallKey
                || !CombatPreferencesFile.Read(settingsPath).DirectionalCoverEnabled)
                throw new InvalidDataException("HUD toggle did not opt in to the validated wall.");
            var enabled = await Shot(from, target, CoverKind.Corner);
            if (enabled.CoverPenalty != 40 || enabled.Raw != classic.Raw - 40)
                throw new InvalidDataException("Campaign wall did not subtract exactly 40 from the raw chance.");

            byte[] beforeSave = CheckpointFile.Encode(original.Capture(catalog.Source.Sha256));
            byte[] settings = File.ReadAllBytes(settingsPath);
            var previousSource = _validatedTempleWallSource;
            SaveCheckpoint();
            _combatPreferences = CombatPreferences.Defaults;
            RestoreCombatPreferences();
            LoadCheckpoint();
            if (ReferenceEquals(original, _campaign) || _campaign?.DirectionalCoverEnabled != true || !choice.ButtonPressed
                || _validatedTempleWallSource?.SourceKey != wallKey || ReferenceEquals(previousSource, _validatedTempleWallSource)
                || !beforeSave.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(catalog.Source.Sha256)))
                || !File.ReadAllBytes(settingsPath).SequenceEqual(settings))
                throw new InvalidDataException("Checkpoint load failed to rebuild the validated wall from the local opt-in.");
            var restored = await Shot(from, target, CoverKind.Corner);
            if (restored.Chance != enabled.Chance || restored.Raw != enabled.Raw)
                throw new InvalidDataException("Restored wall changed the same shot's prediction.");
            var exposed = await Shot(exposedFrom, exposedTarget, CoverKind.None);
            choice.EmitSignal(BaseButton.SignalName.Toggled, false);
            if (_campaign?.DirectionalCoverEnabled != false || choice.ButtonPressed || CombatPreferencesFile.Read(settingsPath).DirectionalCoverEnabled)
                throw new InvalidDataException("Wall campaign opt-out did not take effect.");
            GD.Print($"COV_WALL_CAMPAIGN_OK: {(rpu ? "RPU" : "Vanilla")}; classic {classic.Chance}%, opted-in/loaded {restored.Chance}%, exposed {exposed.Chance}%; HUD clicks executed predicted shots, 5 AP/1 round each; checkpoint unchanged, opt-in rebuilt and opt-out verified.");
        }
        finally
        {
            DiscardCombat();
            _campaign = original;
            _mapCatalog = catalog;
            original.Current.Travel.Arrive(originalLocation);
            _combatPreferences = previousPreference;
            _combatWeapon = previousWeapon;
            _checkingCombatPreferences = false;
            BindCharacter();
            BindCurrentArea();
            ChangeElevation(originalLocation.Elevation);
            _checkingNavigation = checkingNavigation;
            RestoreFile(settingsPath, settingsBackup);
            RestoreFile(checkpointPath, checkpointBackup);
        }

        static void RestoreFile(string path, byte[]? backup)
        {
            if (backup == null) File.Delete(path);
            else File.WriteAllBytes(path, backup);
        }
    }
}
