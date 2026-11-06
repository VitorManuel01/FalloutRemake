using System;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class PreviewHud
{
    private readonly CheckButton _coverChoice = new() { Name = "DirectionalCoverAction", Text = "Cobertura experimental", Disabled = true };
    public Action<bool>? DirectionalCoverRequested;
    private void BuildCoverChoice(Container parent)
    { parent.AddChild(_coverChoice); _coverChoice.Toggled += value => DirectionalCoverRequested?.Invoke(value); }
    public void CoverChoice(bool enabled, int sources, bool canChange)
    {
        _coverChoice.SetPressedNoSignal(enabled); _coverChoice.Disabled = !canChange;
        _coverChoice.TooltipText = $"Cobertura experimental: {(enabled ? "ligada" : "desligada")} · {sources} pedras medidas neste andar. "
            + "Meia cobertura: −20 no acerto e +10 AC. A visibilidade dos objetos não muda a proteção. Alterar somente fora de combate.";
    }
}

public partial class TemplePreview
{
    private CombatPreferences _combatPreferences = CombatPreferences.Defaults;
    private bool _checkingCombatPreferences, _coverRuntimeTest;
    private string CombatPreferencesPath => ProjectSettings.GlobalizePath(_test
        ? "res://.local/combat-preferences-test.json" : "res://.local/combat-preferences.json");
    private bool CanChangeCover => _campaign != null && _combat == null && !_campaign.InCombat
        && _walker?.Moving != true && !InspectorOpen && _campaign.Location.Elevation == _elevation;

    private void RestoreCombatPreferences()
    {
        try { _combatPreferences = _test && !_checkingCombatPreferences ? CombatPreferences.Defaults : CombatPreferencesFile.Read(CombatPreferencesPath); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _combatPreferences = CombatPreferences.Defaults;
            GD.Print("COMBAT_PREFERENCES_UNAVAILABLE: " + error.Message);
            NavigationStatus("Preferências de combate indisponíveis · cobertura experimental desligada");
        }
    }
    private CombatCoverProfile? MeasuredCoverProfile()
    {
        var rows = _measuredNatureCover.Where(r => r.Surface.Elevation == _elevation).Select(r => r.Surface).ToArray();
        return rows.Length == 0 ? null : new CombatCoverProfile(rows);
    }
    private void ApplyCombatCover()
    {
        if (_campaign != null && _campaign.Location.Elevation == _elevation)
            _campaign.ConfigureCombatCover(_combatPreferences.DirectionalCoverEnabled, _campaign.CurrentMap,
                _campaign.Current.Map.Source.Sha256, _elevation, MeasuredCoverProfile());
        RefreshCoverChoice();
    }
    private void RefreshCoverChoice() => _hud.CoverChoice(_combatPreferences.DirectionalCoverEnabled,
        _measuredNatureCover.Count(r => r.Surface.Elevation == _elevation), CanChangeCover);
    private void ChangeCoverPreference(bool enabled)
    {
        if (!CanChangeCover || !_campaign!.ConfigureCombatCover(enabled, _campaign.CurrentMap,
            _campaign.Current.Map.Source.Sha256, _elevation, MeasuredCoverProfile())) { RefreshCoverChoice(); return; }
        _combatPreferences = new(enabled);
        if (!_test || _checkingCombatPreferences)
        {
            try { CombatPreferencesFile.Write(CombatPreferencesPath, _combatPreferences); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                GD.Print("COMBAT_PREFERENCES_SAVE_FAILED: " + error.Message);
                NavigationStatus("Cobertura aplicada nesta sessão · não foi possível salvar a preferência");
            }
        }
        RefreshCoverChoice();
    }
    private static string CoverSummary(ToHitBreakdown hit) => hit.Cover switch
    {
        CoverKind.Half => $" · meia cobertura (−{hit.CoverPenalty} acerto, +{hit.CoverArmorClassBonus} AC)",
        CoverKind.Corner => $" · quina (−{hit.CoverPenalty} acerto)",
        CoverKind.Full => " · cobertura total · tiro bloqueado",
        _ => ""
    };
}
