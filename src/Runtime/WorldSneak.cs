using System;
using System.IO;
using System.Text.Json.Serialization;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// The dude's Sneak mode (optional, inside the checkpoint; absent when off): whether the last sneak roll worked and the
/// game time of the next sneak event.
/// </summary>
public sealed record SavedSneak([property: JsonRequired] bool Working, [property: JsonRequired] long NextCheck);

public enum SneakToggleStatus { Ready, InCombat }

/// <summary>
/// CE's Sneak mode (DUDE_STATE_SNEAKING, toggled by the Sneak skill). Turning it on rolls Sneak at once and the sneak
/// event rolls it again on game time (SneakRules); watchers then perceive the dude less (CritterSight, DudeSneak.Reach).
/// Leaving the map turns it off (_queue_leaving_map clears the event with _critter_sneak_clear). The dude never runs here,
/// so the run that ends sneaking without Silent Running does not arise.
/// </summary>
public sealed partial class WorldSession
{
    private bool _sneaking, _sneakWorking;
    private long _sneakNext;

    /// <summary>The Sneak mode is on (CE dudeHasState(DUDE_STATE_SNEAKING)): the HUD's SNEAK indicator.</summary>
    public bool Sneaking => _sneaking;
    /// <summary>The dude's sneak as watchers meet it now; inside an open fight, the fight's own.</summary>
    public DudeSneak Sneak => _activeFight is { Turn.Over: false } fight ? fight.PlayerSneak : _sneaking ? new(true, _sneakWorking, Sheet.Skill(CharacterSkill.Sneak)) : default;
    /// <summary>Game time of the next sneak event; meaningful while sneaking.</summary>
    public long SneakNextCheck => _sneakNext;

    /// <summary>dudeToggleState(DUDE_STATE_SNEAKING) outside a fight: on rolls Sneak now, off drops the pending event.</summary>
    public SneakToggleStatus ToggleSneak(ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (InCombat) return SneakToggleStatus.InCombat;
        if (_sneaking) { ResetSneak(); return SneakToggleStatus.Ready; }
        _sneaking = true; _sneakNext = _gameTime;
        SneakEvent(random);
        return SneakToggleStatus.Ready;
    }

    // sneakEventProcess at the event's own time.
    private void SneakEvent(ICombatRandom random)
    {
        PlayerCharacter sheet = Sheet;
        var (working, wait) = SneakRules.Check(sheet.Skill(CharacterSkill.Sneak), sheet.CriticalChance, _sneakNext, random);
        _sneakWorking = working; _sneakNext += wait;
    }

    // Game time moved on: every sneak event due by now rolls. Without a random source the events wait for the next call.
    private void AdvanceSneak(ICombatRandom? random)
    {
        while (_sneaking && random != null && _sneakNext <= _gameTime) SneakEvent(random);
    }

    private void BeginFightSneak(CombatSession session) { if (_sneaking) session.BeginSneak(new(true, _sneakWorking, Sheet.Skill(CharacterSkill.Sneak)), _sneakNext); }
    // An applied fight hands back the sneak its rounds left.
    private void KeepFightSneak(CombatSession fight) { if (_sneaking) { _sneakWorking = fight.PlayerSneak.Working; _sneakNext = fight.SneakNext; } }

    private void ResetSneak() { _sneaking = false; _sneakWorking = false; _sneakNext = 0; }

    private SavedSneak? CaptureSneak() => _sneaking ? new SavedSneak(_sneakWorking, _sneakNext) : null;

    // After the combat state (game time): the next event is no further ahead than a success's wait; one already due
    // (time advanced without a random source) rolls at the next advance.
    private void RestoreSneak(SavedSneak? saved)
    {
        ResetSneak();
        if (saved == null) return;
        if (saved.NextCheck < CriticalRules.GameStartTicks || saved.NextCheck > _gameTime + SneakRules.SuccessTicks) throw new InvalidDataException("Checkpoint sneak event is not possible.");
        _sneaking = true; _sneakWorking = saved.Working; _sneakNext = saved.NextCheck;
    }
}
