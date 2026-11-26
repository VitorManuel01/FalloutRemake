using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _explosivePreparationTest;
    // A blast outside combat left survivors: CheckEncounter opens the fight it requested (WorldSession.ExplosionEncounter).
    private bool _explosionFightPending;
    private ExplosivePreparationWindow? _explosivePreparation;
    private void CloseExplosivePreparation()
    {
        if (_explosivePreparation == null) return;
        _explosivePreparation.Hide(); _explosivePreparation.QueueFree(); _explosivePreparation = null;
    }
    private ExplosiveProposal ProposeExplosivePreparation(CarriedItem item, int seconds)
    {
        if (_campaign == null || _elevation != _campaign.Location.Elevation) return new(ExplosiveProposalStatus.Unavailable);
        if (_combat != null)
        {
            if (_combat.Active is not { IsPlayer: true } fighter) return new(ExplosiveProposalStatus.Busy);
            int cost = _combat.InventoryOpen ? 0 : CombatSession.InventoryCost(fighter);
            if (fighter.ActionPoints < cost) return new(ExplosiveProposalStatus.Busy);
        }
        bool demolitionExpert = !_explosiveRehearsalMode && _campaign.Perks.Has(Perk.DemolitionExpert);
        var proposed = ExplosiveUseProposal.Create(_campaign, item, seconds, SkillRollOutcome.Success, _walker?.Moving == true, demolitionExpert);
        return _explosiveRehearsalMode && proposed.Status == ExplosiveProposalStatus.Ready && !RehearsalPlacementInRange()
            ? new(ExplosiveProposalStatus.Unavailable) : proposed;
    }
    private void OpenExplosivePreparation(CarriedItem item) => OpenExplosivePreparation(item, false);
    private void OpenExplosivePreparation(CarriedItem item, bool fromHud)
    {
        ExplosiveProposal proposal = ProposeExplosivePreparation(item, ExplosiveTimer.DefaultSeconds);
        if (proposal.Status != ExplosiveProposalStatus.Ready)
        {
            if (_combat != null && _combat.Active is { IsPlayer: true } fighter && fighter.ActionPoints < (_combat.InventoryOpen ? 0 : CombatSession.InventoryCost(fighter)))
                NavigationStatus($"Ação recusada · armar explosivo custa {CombatSession.InventoryCost(fighter)} AP");
            else
                NavigationStatus(PreparationHint(proposal.Status));
            RefreshBag();
            return;
        }
        CloseBarrierEffectReview(); CloseUseClock(); CloseExplosivePreparation(); CloseBag(); CloseLoot(); CloseInventory(); ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new ExplosivePreparationWindow { Size = new(518, 324), Theme = _hud.GetChild<Control>(0).Theme,
            Icon = ActiveExplosiveIcon(item),
            Propose = seconds => ProposeExplosivePreparation(item, seconds), Explain = PreparationHint };
        _explosivePreparation = dialog;
        dialog.SubmitRequested = plan =>
        {
            if (_explosivePreparation != dialog) return; // Late callbacks after close/load cannot affect the current session.
            if (_campaign == null || _elevation != _campaign.Location.Elevation)
            { dialog.Reject(ExplosivePreparationWindow.Hint(ExplosiveProposalStatus.Unavailable)); return; }
            if (!_explosiveRehearsalMode && plan != null)
            {
                bool demolitionExpert = _campaign.Perks.Has(Perk.DemolitionExpert);
                SkillRollOutcome outcome = SkillRollOutcome.Success;
                if (!demolitionExpert)
                {
                    var rng = new SeededCombatRandom(_combatSeed ?? (ulong)DateTime.UtcNow.Ticks);
                    outcome = PercentileSkillCheck.Roll(_campaign.Sheet.Skill(CharacterSkill.Traps), 0, _campaign.Sheet.CriticalChance,
                        _campaign.GameTime / CriticalRules.TicksPerDay >= 1, () => rng.Between(1, 100)).Outcome;
                }
                plan = plan with { Schedule = ExplosiveTimer.Plan(plan.Schedule.SelectedSeconds, outcome, demolitionExpert) };
            }
            if (_combat != null && !_combat.SpendItemUseActionPoints())
            { dialog.Reject("AP insuficientes para armar o explosivo neste turno."); return; }
            ExplosiveCommitResult result = _campaign.CommitExplosiveUse(plan, _walker?.Moving == true);
            if (result.Status != ExplosiveCommitStatus.Ready)
            { dialog.Reject("A situação mudou. Feche e prepare novamente; o item foi preservado."); return; }
            CloseExplosivePreparation(); RefreshPlacedUses(); RefreshContainerVisuals(); RefreshModularHud(); UpdateCamera();
            if (_explosiveRehearsalMode)
            {
                NavigationStatus($"Explosivo posicionado · {result.Use!.Allocation.Schedule.SelectedSeconds} s pausados · K para salvar");
                return;
            }
            PlayExplosiveArmSfx();
            if (result.Use!.Allocation.RemainingTicks == 0)
            {
                ResolveDueExplosives();
                return;
            }
            // Canonical Fallout 2 (proto.msg {589}): confirm the chosen timer without spoiling a failed Traps roll
            // until the premature detonation actually triggers (misc.msg {4000}).
            // NavigationStatus already appends once to the bottom HUD log.
            NavigationStatus($"Você ajustou o temporizador ({result.Use.Allocation.Schedule.SelectedSeconds} s).");
        };
        void Cancel() { if (_explosivePreparation != dialog) return; CloseExplosivePreparation(); if (!fromHud) OpenBag(); }
        dialog.Canceled += Cancel; dialog.CloseRequested += Cancel;
        _hud.AddChild(dialog); dialog.PopupCenteredClamped(new Vector2I(518, 324), .92f);
    }

    private void AdvanceLiveExplosiveTime(int ticks, List<string>? combatLines = null)
    {
        if (_explosiveRehearsalMode || _campaign == null || ticks <= 0) return;
        int remaining = ticks;
        while (remaining > 0 && _campaign.ItemUses.Any(u => u.Allocation.Phase == ItemUsePhase.Placed))
        {
            UseTimeAdvance step = _campaign.AdvanceUseTime(remaining);
            remaining = step.UnusedTicks;
            if (step.Due.Length > 0) ResolveDueExplosives(combatLines);
            if (_campaign == null || step.AppliedTicks == 0 && step.Due.Length == 0) break;
        }
        RefreshPlacedUses();
    }

    private void ResolveDueExplosives(List<string>? combatLines = null)
    {
        if (_campaign == null || _explosiveRehearsalMode) return;
        var random = new SeededCombatRandom(_combatSeed ?? (ulong)DateTime.UtcNow.Ticks);
        int bonusDamage = _campaign.Perks.Has(Perk.DemolitionExpert) ? 10 : 0;
        foreach (WorldItemUse due in _campaign.DueItemUses)
        {
            if (_campaign.ProfileForExplosive(due) is not { } explosive) continue;
            ActorLocation center = due.Allocation.Placement;
            CombatSession? fight = _combat != null && center.Map == _campaign.CurrentMap && center.Elevation == _campaign.Location.Elevation
                ? _combat : null;
            int fightLogStart = fight?.Log.Count ?? 0;
            bool visibleMap = center.Map == _campaign.CurrentMap;
            bool visibleElev = visibleMap && center.Elevation == _elevation;
            Vector3? blastWorldPos = visibleElev && _layout != null
                ? Point(Geometry.FalloutGrid.HexCenter(center.Hex) - _layout.Origin, 0f)
                : null;
            bool premature = due.Allocation.Schedule.Expiry == ExplosiveExpiry.Premature;
            int selectedSec = due.Allocation.Schedule.SelectedSeconds;
            int actualSec = (due.Allocation.Schedule.DelayTicks + ExplosiveTimer.TicksPerSecond - 1) / ExplosiveTimer.TicksPerSecond;
            bool barrierOpened = false;
            if (_directory != null && center.Map == 3 && center.Elevation == 1)
            {
                try
                {
                    Prototype replacement = new PrototypeCatalog(new ResourceCatalog(new GameData(_directory).Read)).Get(TempleBarrierEffectProposal.ReplacementPid);
                    BarrierEffectProposal proposed = TempleBarrierEffectProposal.Create(_campaign, due.Allocation.Id, replacement);
                    if (proposed.Status == BarrierEffectStatus.Ready && proposed.Plan != null)
                    {
                        if (InCombat)
                        {
                            BarrierCommitResult committed = _campaign.CommitBarrierEffect(proposed.Plan, Guid.NewGuid(), false);
                            barrierOpened = committed.Status == BarrierCommitStatus.Ready;
                        }
                        else
                        {
                            BarrierCommitResult committed = ApplyBarrierEffect(proposed.Plan, Guid.NewGuid());
                            barrierOpened = committed.Status == BarrierCommitStatus.Ready;
                        }
                    }
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
            if (!barrierOpened) _campaign.CompleteDueUse(due.Allocation.Id);

            // Trigger authentic 3D explosion VFX + layered explosion audio after any barrier BuildWorld() rebuild.
            if (visibleMap)
                PlayExplosionSfx(barrierOpened);
            if (blastWorldPos.HasValue)
            {
                Vector3 fxPos = blastWorldPos.Value;
                if (barrierOpened && center.Map == 3 && center.Elevation == 1 && _layout != null)
                {
                    Vector3 barrierPos = Point(Geometry.FalloutGrid.HexCenter(14322) - _layout.Origin, 0f);
                    fxPos = fxPos.Lerp(barrierPos, 0.35f);
                }
                SpawnExplosionVfx(fxPos, barrierOpened, center.Map, center.Elevation);
            }
            if (premature)
            {
                string prematureMsg = actualSec == 0
                    ? "Devido ao seu manuseio inábil (Armadilhas), o explosivo detonou instantaneamente!"
                    : $"Devido ao seu manuseio inábil (Armadilhas), o explosivo detonou prematuramente ({actualSec} s em vez de {selectedSec} s)!";
                if (combatLines != null) combatLines.Add(prematureMsg);
                else _hud.Modular.AppendLog("explosion", prematureMsg, repeat: true);
            }
            if (fight != null)
            {
                if (!fight.Turn.Over)
                    fight.ApplyExplosion(center.Hex, explosive.SceneryRadius, explosive.MinimumDamage, explosive.MaximumDamage, bonusDamage);
                CombatEvent[] blastEvents = fight.Log.Skip(fightLogStart).ToArray();
                if (combatLines == null) ApplyCombatEvents(blastEvents);
                else
                {
                    foreach (ExplosionTriggered blast in blastEvents.OfType<ExplosionTriggered>())
                    {
                        string summary = blast.Hits.Length == 0
                            ? $"Explosivo detonou no hex {blast.CenterHex}{(barrierOpened ? " · passagem aberta" : "")}"
                            : $"Explosivo detonou no hex {blast.CenterHex}{(barrierOpened ? " · passagem aberta" : "")}: "
                              + string.Join(" · ", blast.Hits.Select(h => $"{CombatName(h.TargetId)} −{h.Damage} HP ({h.HitPoints} HP)"));
                        combatLines.Add(summary);
                    }
                    foreach (CombatantDied died in blastEvents.OfType<CombatantDied>())
                        combatLines.Add($"{CombatName(died.CombatantId)} morreu na explosão" + (died.Experience > 0 ? $" · +{died.Experience} XP" : ""));
                }
            }
            else if (!InCombat)
            {
                ExplosionTriggered blast = _campaign.ApplyExplosion(center, explosive.SceneryRadius,
                    explosive.MinimumDamage, explosive.MaximumDamage, bonusDamage, random, out bool playerDied);
                bool caveInDeath = _campaign.HitPoints <= 0;
                if (playerDied || caveInDeath)
                {
                    ResetWalker();
                    NavigationStatus(caveInDeath ? "Você morreu no desabamento." : "Você morreu na explosão · a prévia voltou ao início do Templo.");
                    GD.Print(caveInDeath ? "CAVE_IN_DEATH" : "EXPLOSION_DEATH");
                    return;
                }
                if (!barrierOpened && center.Map == _campaign.CurrentMap && center.Elevation == _elevation)
                {
                    bool walking = _walkMode;
                    BuildWorld();
                    if (walking && _walker != null) ToggleWalkMode();
                }
                string hitText = blast.Hits.Length == 0 ? "nenhum alvo atingido"
                    : string.Join(", ", blast.Hits.Select(h => $"{(h.TargetId == "player" ? "você" : CombatName(h.TargetId))} −{h.Damage} HP ({h.HitPoints} HP)"));
                string msg = barrierOpened
                    ? $"Explosão! Passagem da barreira aberta · {hitText} · K para salvar"
                    : $"Explosivo detonou no hex {center.Hex} · {hitText}";
                NavigationStatus(msg);
                // _report_explosion requests a fight with the blast's first survivor; it opens once the walker stands on a whole hex.
                _explosionFightPending = true;
            }
        }
        RefreshRatCollapse(combatLines);
        RefreshPlacedUses(); RefreshModularHud(); RefreshDoorAction();
    }

    private void RefreshRatCollapse(List<string>? combatLines = null)
    {
        if (_campaign == null) return;
        foreach (string line in _campaign.TakeRatCollapseLines())
        {
            if (combatLines == null) _hud.Modular.AppendLog("explosion", line, repeat: true);
            else combatLines.Add(line);
        }
        if (InCombat || _campaign.CurrentMap != RatCollapseProfile.Map || _elevation != RatCollapseProfile.Elevation
            || _shownRatCollapseStage == _campaign.RatCollapseStage) return;
        bool walking = _walkMode;
        BuildWorld();
        if (walking && _walker != null) ToggleWalkMode();
    }
}
