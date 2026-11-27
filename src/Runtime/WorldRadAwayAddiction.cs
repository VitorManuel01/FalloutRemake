using System;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 30: RadAway addiction (CE item.cc, engine rules; the amounts are the RPU PRO's). Taking RadAway first
/// restarts a pending withdrawal (_item_wd_clear_all: an active one ends, item.msg 3, and starts again after the PRO's
/// onset). Then, unless addicted (GVAR_RADAWAY_ADDICT 25), random(1, 100) at most the PRO's chance (10; x2 Chem Reliant,
/// /2 Chem Resistant, /2 Flower Child) addicts: GVAR 25 = 1 and a withdrawal starts after the onset (14400 minutes). The start
/// applies PERK_RADAWAY_ADDICTION (57: stat 31 −20) and prints its perk.msg description (1158); 10080 minutes later
/// (/2 Chem Reliant, /2 Flower Child) it ends: the effect comes off, item.msg 3, GVAR 25 = 0.
/// </summary>
public static class RadAwayAddictionRules
{
    public const int Global = 25, Perk = 57, Chance = 10, OnsetMinutes = 14400, DurationMinutes = 10080;
}

/// <summary>The queued withdrawal event: a start (the perk's effect begins) or its end, at <see cref="DueTick"/>.</summary>
public sealed record SavedWithdrawal([property: JsonRequired] long DueTick, [property: JsonRequired] bool Start);

public sealed partial class WorldSession
{
    private bool _radAwayAddicted;
    private SavedWithdrawal? _withdrawal;

    /// <summary>GVAR_RADAWAY_ADDICT: the dude is addicted to RadAway.</summary>
    public bool RadAwayAddicted => _radAwayAddicted;
    /// <summary>The queued RadAway withdrawal event, if any.</summary>
    public SavedWithdrawal? RadAwayWithdrawal => _withdrawal;
    /// <summary>The withdrawal's perk effect holds while its end is queued.</summary>
    public bool InRadAwayWithdrawal => _withdrawal is { Start: false };
    private int WithdrawalResistance => InRadAwayWithdrawal ? PerkCatalog.Get(RadAwayAddictionRules.Perk).StatModifier : 0;
    private int? RadAwayAddictionGlobal(int index) => index == RadAwayAddictionRules.Global ? (_radAwayAddicted ? 1 : 0) : null;

    private int WithdrawalMinutes(int minutes) =>
        minutes / (Character.Has(CharacterTrait.ChemReliant) ? 2 : 1) / (Perks.Has(Perk.FlowerChild) ? 2 : 1);

    // _item_d_take_drug's withdrawal part for RadAway: the restart before the effects, the addiction roll after them.
    private void RestartRadAwayWithdrawal(long now)
    {
        if (_withdrawal == null) return;
        if (!_withdrawal.Start) EndWithdrawalEffect();
        _withdrawal = new SavedWithdrawal(now + (long)RadAwayAddictionRules.OnsetMinutes * TicksPerMinute, true);
    }

    private int RadAwayAddictionChance()
    {
        int chance = RadAwayAddictionRules.Chance;
        if (Character.Has(CharacterTrait.ChemReliant)) chance *= 2;
        if (Character.Has(CharacterTrait.ChemResistant)) chance /= 2;
        if (Perks.Has(Perk.FlowerChild)) chance /= 2;
        return chance;
    }

    private void RollRadAwayAddiction(long now, ICombatRandom random)
    {
        if (_radAwayAddicted) return;
        if (random.Between(1, 100) > RadAwayAddictionChance()) return;
        _withdrawal = new SavedWithdrawal(now + (long)RadAwayAddictionRules.OnsetMinutes * TicksPerMinute, true);
        _radAwayAddicted = true;
    }

    private void EndWithdrawalEffect() => _radiationLines.Add(GameText("item", 3));

    // withdrawalEventProcess: a start applies the perk (its description) and queues the end; the end clears the addiction.
    private void ProcessWithdrawal(long now)
    {
        if (_withdrawal is not { } due || due.DueTick > now) return;
        if (due.Start)
        {
            _withdrawal = new SavedWithdrawal(due.DueTick + (long)WithdrawalMinutes(RadAwayAddictionRules.DurationMinutes) * TicksPerMinute, false);
            _radiationLines.Add(GameText("perk", 1101 + RadAwayAddictionRules.Perk));
            return;
        }
        _withdrawal = null;
        EndWithdrawalEffect();
        _radAwayAddicted = false;
    }

    private void ResetRadAwayAddiction() { _radAwayAddicted = false; _withdrawal = null; }

    /// <summary>Checkpoint: addicted exactly while a withdrawal is queued, its start within the onset and its end within the duration.</summary>
    private void RestoreRadAwayAddiction(bool addicted, SavedWithdrawal? withdrawal)
    {
        ResetRadAwayAddiction();
        if (!addicted && withdrawal == null) return;
        long limit = _gameTime + (long)(withdrawal?.Start == true ? RadAwayAddictionRules.OnsetMinutes : RadAwayAddictionRules.DurationMinutes) * TicksPerMinute;
        if (!addicted || withdrawal == null || withdrawal.DueTick <= _gameTime || withdrawal.DueTick > limit)
            throw new InvalidDataException("Checkpoint RadAway addiction does not match its queued withdrawal.");
        _radAwayAddicted = true;
        _withdrawal = withdrawal;
    }
}
