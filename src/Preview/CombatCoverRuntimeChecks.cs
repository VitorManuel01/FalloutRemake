using System;
using System.IO;
using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private void CheckCombatCoverRuntime()
    {
        if (_campaign?.CurrentMap != 4 || _mapCatalog == null) throw new InvalidDataException("Cover runtime test needs Arroyo.");
        CheckMeasuredNatureCover();
        byte[]? oldPreference = File.Exists(CombatPreferencesPath) ? File.ReadAllBytes(CombatPreferencesPath) : null;
        byte[]? oldCheckpoint = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        var previous = _combatPreferences; bool nature = _natureEnabled;
        _checkingCombatPreferences = true;
        try
        {
            var choice = (CheckButton)_hud.FindChild("DirectionalCoverAction", true, false);
            byte[] before = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
            int batches = _natureBatches.Count;
            if (choice.ButtonPressed || _campaign.DirectionalCoverEnabled || choice.Disabled)
                throw new InvalidDataException("Experimental cover must default off and be available between fights.");
            choice.EmitSignal(BaseButton.SignalName.Toggled, true);
            int sources = _campaign.CombatCoverSourceCount;
            if (!choice.ButtonPressed || !_campaign.DirectionalCoverEnabled || sources < 1
                || !CombatPreferencesFile.Read(CombatPreferencesPath).DirectionalCoverEnabled
                || _natureBatches.Count != batches || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
                throw new InvalidDataException("HUD opt-in failed to register measured sources independently of checkpoint and scene batches.");
            byte[] preference = File.ReadAllBytes(CombatPreferencesPath);
            SetNatureModels(false);
            if (_campaign.CombatCoverSourceCount != sources) throw new InvalidDataException("Visibility changed physical cover.");
            var oldWorld = _campaign; SaveCheckpoint(); LoadCheckpoint();
            if (ReferenceEquals(oldWorld, _campaign) || !_campaign.DirectionalCoverEnabled || _campaign.CombatCoverSourceCount != sources
                || !preference.SequenceEqual(File.ReadAllBytes(CombatPreferencesPath))
                || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
                throw new InvalidDataException("Actual save/load did not reapply independent cover choice and newly measured geometry.");
            ResetWalker();
            if (!_campaign.DirectionalCoverEnabled || _campaign.CombatCoverSourceCount != sources)
                throw new InvalidDataException("Reset lost the choice or failed to rebuild cover geometry.");
            _combatPreferences = CombatPreferences.Defaults; RestoreCombatPreferences(); ApplyCombatCover();
            if (!_campaign.DirectionalCoverEnabled) throw new InvalidDataException("Preference reload did not restore explicit opt-in.");
            choice.EmitSignal(BaseButton.SignalName.Toggled, false);
            if (_campaign.DirectionalCoverEnabled || choice.ButtonPressed || CombatPreferencesFile.Read(CombatPreferencesPath).DirectionalCoverEnabled)
                throw new InvalidDataException("Explicit opt-out failed.");
            GD.Print($"COV_WORLD_PROFILE_OK: {sources} measured sources bound to real WorldSession; HUD opt-in/off, preference reload, actual checkpoint replacement and reset/rebuild verified; campaign checkpoint bytes unchanged. Ranged WorldSession attacks are covered separately by synthetic fixtures.");
        }
        finally
        {
            _combatPreferences = previous; SetNatureModels(nature); ApplyCombatCover(); _checkingCombatPreferences = false;
            if (oldPreference == null) { if (File.Exists(CombatPreferencesPath)) File.Delete(CombatPreferencesPath); }
            else File.WriteAllBytes(CombatPreferencesPath, oldPreference);
            if (oldCheckpoint == null) { if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath); }
            else File.WriteAllBytes(CheckpointPath, oldCheckpoint);
        }
    }
}
