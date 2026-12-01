using System;
using System.Linq;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // Exploration game time: CE adds one tick per 100 ms outside combat (_script_chk_timed_events). It runs poison and the
    // creatures' wandering; it pauses with the inspector windows (_Process returns early) and during the automated checks.
    private double _gameTimeCarry;
    // The automated checks keep the creatures still unless a check asks for wandering itself.
    private bool _wanderInChecks;

    private void AdvanceGameTime(double seconds)
    {
        if (_campaign == null || InCombat || _checkingNavigation) { _gameTimeCarry = 0; return; }
        _gameTimeCarry += seconds;
        int ticks = (int)(_gameTimeCarry * PoisonRules.TicksPerSecond);
        if (ticks == 0) return;
        _gameTimeCarry -= (double)ticks / PoisonRules.TicksPerSecond;
        ApplyGameTime(ticks);
    }

    // KLA-001 slice 29: radiation sickness and the radiation drugs print to the HUD log (misc.msg, item.msg), as CE's monitor.
    private void ShowRadiationLines()
    {
        if (_campaign == null) return;
        foreach (string line in _campaign.TakeRadiationLines()) _hud.Modular.AppendLog("exploration", line, repeat: true);
    }

    private void ApplyGameTime(int ticks)
    {
        DudeSneak sneak = _campaign!.Sneak;
        WorldTimeAdvance step = _campaign.AdvanceTime(ticks, _test && !_wanderInChecks ? null : _wanderRandom, ReservedForWalker(), _sneakRandom);
        // A sneak event changed the roll: the creatures look again.
        if (_campaign.Sneak != sneak) _encounterCheckedHex = -1;
        ShowRadiationLines();
        if (step.Died)
        {
            bool radiationDeath = _campaign.RadiationDeath, caveInDeath = !radiationDeath && _campaign.HitPoints <= 0;
            ResetWalker();
            NavigationStatus(radiationDeath ? "Você morreu de doença por radiação · a prévia voltou ao início do Templo."
                : caveInDeath ? "Você morreu no desabamento." : "Você morreu envenenado · a prévia voltou ao início do Templo.");
            GD.Print(radiationDeath ? "RADIATION_DEATH" : caveInDeath ? "CAVE_IN_DEATH" : "POISON_DEATH");
            return;
        }
        ShowWanderers(step.Wandered);
        StartCritterRuns();
        RefreshBrahminDung();
        OpenTownsfolkTalkRequest();
        OpenCameronGreeting();
        ShowWanderTraps();
        if (_campaign.ItemUses.Any(u => u.Allocation.Phase == ItemUsePhase.Placed))
            AdvanceLiveExplosiveTime(ticks);
        RefreshRatCollapse();
        if (_campaign == null || step.HitPointsLost == 0) return;
        RefreshDoorAction();
        NavigationStatus($"O veneno tira {step.HitPointsLost} HP · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP"
            + (step.Poison.Active ? $" · envenenado ({step.Poison.Level})" : " · você se sente melhor"));
    }
}
