using System;
using System.IO;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private CombatPresentationSettings _combatPresentation = CombatPresentationSettings.Defaults;
    private bool _checkingCombatPresentation;
    private bool _updatingCombatSpeedUi;

    private string CombatPresentationPath => ProjectSettings.GlobalizePath(_test
        ? "res://.local/combat-presentation-test.json" : "res://.local/combat-presentation.json");

    private double EffectiveAnimationSpeed =>
        (_test && !_checkingCombatPresentation) ? 1.0 : _combatPresentation.AnimationSpeed;

    private double EffectiveCameraSpeed =>
        (_test && !_checkingCombatPresentation) ? 1.0 : _combatPresentation.CameraSpeed;

    private double EffectiveTransitionScale =>
        (_test && !_checkingCombatPresentation) ? 1.0 : _combatPresentation.TransitionScale;

    private double ScaledCombatStepSeconds => StepSeconds / EffectiveAnimationSpeed;
    private double ScaledCombatLungeSeconds => LungeSeconds / EffectiveAnimationSpeed;
    private double ScaledEnemyTurnDelay => EnemyTurnDelay * EffectiveTransitionScale;

    private void RestoreCombatPresentationSettings()
    {
        try
        {
            _combatPresentation = _test && !_checkingCombatPresentation
                ? CombatPresentationSettings.Defaults
                : CombatPresentationSettingsFile.Read(CombatPresentationPath);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _combatPresentation = CombatPresentationSettings.Defaults;
            GD.Print("COMBAT_PRESENTATION_UNAVAILABLE: " + error.Message);
        }
        ApplyCombatPresentationSettings();
    }

    private void ApplyCombatPresentationSettings()
    {
        _hud.Modular.Hatch.TransitionDurationScale = (float)EffectiveTransitionScale;
        RefreshCombatSpeedControls();
    }

    private void SetCombatPresentationSettings(CombatPresentationSettings settings, bool persist = true)
    {
        _combatPresentation = settings.Normalized();
        ApplyCombatPresentationSettings();
        if (!persist || (_test && !_checkingCombatPresentation)) return;
        try { CombatPresentationSettingsFile.Write(CombatPresentationPath, _combatPresentation); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GD.Print("COMBAT_PRESENTATION_SAVE_FAILED: " + error.Message);
            NavigationStatus("Velocidade de combate aplicada nesta sessão · não foi possível salvar a preferência");
        }
    }

    private void SelectCombatPresentationPreset(CombatPresentationPreset preset) =>
        SetCombatPresentationSettings(CombatPresentationSettings.FromPreset(preset));

    private void OnHudCombatPresetSelected(int index)
    {
        if (_updatingCombatSpeedUi) return;
        CombatPresentationPreset preset = index switch
        {
            0 => CombatPresentationPreset.Modern,
            1 => CombatPresentationPreset.Classic,
            _ => CombatPresentationPreset.Custom
        };
        if (preset == CombatPresentationPreset.Custom)
        {
            SetCombatPresentationSettings(_combatPresentation with { Preset = CombatPresentationPreset.Custom });
            return;
        }
        SelectCombatPresentationPreset(preset);
    }

    private void OnHudCombatSliderChanged(double? anim = null, double? cam = null, double? trans = null)
    {
        if (_updatingCombatSpeedUi) return;
        var next = new CombatPresentationSettings(
            CombatPresentationPreset.Custom,
            anim ?? _combatPresentation.AnimationSpeed,
            cam ?? _combatPresentation.CameraSpeed,
            trans ?? _combatPresentation.TransitionScale);
        SetCombatPresentationSettings(next);
    }

    private void RefreshCombatSpeedControls()
    {
        if (_updatingCombatSpeedUi) return;
        _updatingCombatSpeedUi = true;
        try
        {
            int presetIndex = _combatPresentation.Preset switch
            {
                CombatPresentationPreset.Classic => 1,
                CombatPresentationPreset.Custom => 2,
                _ => 0
            };
            _hud.SetCombatSpeedPreset(presetIndex);
            if (_modularWindow != null && GodotObject.IsInstanceValid(_modularWindow))
            {
                if (_modularWindow.FindChild("CombatPresetOption", true, false) is OptionButton presetOption)
                    presetOption.Select(presetIndex);
                if (_modularWindow.FindChild("CombatAnimSpeedSlider", true, false) is HSlider animSlider)
                    animSlider.Value = _combatPresentation.AnimationSpeed;
                if (_modularWindow.FindChild("CombatAnimSpeedTitle", true, false) is Label animLabel)
                    animLabel.Text = $"Velocidade de animação: {_combatPresentation.AnimationSpeed:0.00}×";
                if (_modularWindow.FindChild("CombatCameraSpeedSlider", true, false) is HSlider camSlider)
                    camSlider.Value = _combatPresentation.CameraSpeed;
                if (_modularWindow.FindChild("CombatCameraSpeedTitle", true, false) is Label camLabel)
                    camLabel.Text = $"Velocidade da câmera: {_combatPresentation.CameraSpeed:0.00}×";
                if (_modularWindow.FindChild("CombatTransitionSlider", true, false) is HSlider transSlider)
                    transSlider.Value = _combatPresentation.TransitionScale;
                if (_modularWindow.FindChild("CombatTransitionTitle", true, false) is Label transLabel)
                    transLabel.Text = $"Duração de transições: {_combatPresentation.TransitionScale:0.00}×";
            }
        }
        finally { _updatingCombatSpeedUi = false; }
    }
}
