using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public enum DrugUseStatus { Ready, NoItem, Unsupported, Busy, InCombat }
/// <summary>Result of taking a drug: the rolled amount, the HP actually restored (capped at the maximum) and the HP after.</summary>
public sealed record DrugUseResult(DrugUseStatus Status, int Rolled = 0, int Healed = 0, int HitPoints = 0);

/// <summary>
/// Healing Powder (PID 273) as read from its original PRO: immediate random 8–18 current HP (stat −2 → stat 35) and
/// PE −1 (stat 1, amount −1), and 360 game minutes later PE +1 (first delayed amounts 0, 0, +1). Both parts apply: the
/// PE change is a drug bonus stat on the sheet, its reversal a timed event on the game clock (WorldSession drug effects).
/// The prototype is pinned to its source fingerprint, like the explosive profile.
/// </summary>
public static class HealingDrugProfile
{
    public const int Pid = 273, MinimumHealing = 8, MaximumHealing = 18;
    /// <summary>The PRO's third effect: PE (stat 1) −1 now, +1 after 360 game minutes.</summary>
    public const int PenaltyStat = 1, PenaltyAmount = -1, RestoreAmount = 1, RestoreMinutes = 360;
    public const string SourcePrototypeHash = "144249197661F7B116EB3B6A4958326EA7D7920438D818FA9979F569D344FA51";

    /// <summary>Trusted identity: the fingerprint pins the PRO bytes whose effect <see cref="Matches"/> confirms.</summary>
    public static bool Supported(Prototype? prototype) => prototype is { Pid: Pid, Type: 0, Subtype: DrugPrototypeData.Subtype, ScriptId: -1 }
        && prototype.Resource.Size == 125 && prototype.Resource.Sha256 == SourcePrototypeHash;

    /// <summary>The original effect this profile applies: stat −2 → random current HP between the first two amounts.</summary>
    public static bool Matches(DrugPrototypeData drug)
    {
        ArgumentNullException.ThrowIfNull(drug);
        int[] stats = drug.Stats, amounts = drug.Immediate, first = drug.First, second = drug.Second;
        return drug.Pid == Pid && stats[0] == DrugPrototypeData.RandomStat && stats[1] == DrugPrototypeData.CurrentHitPoints
            && amounts[0] == MinimumHealing && amounts[1] == MaximumHealing
            && stats[2] == PenaltyStat && amounts[2] == PenaltyAmount && drug.FirstDelayMinutes == RestoreMinutes
            && first[0] == 0 && first[1] == 0 && first[2] == RestoreAmount && drug.SecondDelayMinutes == 0 && second.All(v => v == 0);
    }

    /// <summary>CE _perform_drug_effect with stat −2: randomBetween(amount[0], amount[1]).</summary>
    public static int RollHealing(ICombatRandom random) => (random ?? throw new ArgumentNullException(nameof(random))).Between(MinimumHealing, MaximumHealing);
}

public sealed partial class WorldSession
{
    /// <summary>
    /// Takes one carried unit of a supported healing drug outside combat (CE uses no AP then). Healing above the maximum is
    /// lost, as critterAdjustHitPoints clamps it; taking it unhurt is allowed and wastes it, as in the original.
    /// </summary>
    public DrugUseResult UseDrug(CarriedItem item, ICombatRandom random, bool moving)
    {
        ArgumentNullException.ThrowIfNull(random);
        DrugUseStatus status = CanUseDrug(item, moving);
        if (status != DrugUseStatus.Ready) return new(status);
        // KLA-001 slice 29: RadAway and Rad-X (WorldRadiation).
        if (RadiationDrugProfile.Supported(CarriedPrototype(item)) is { } radiationDrug)
        {
            if (_areas[item.Map].Items.ConsumeCarried(item.OwnerKey, item.Source.Key, 1) != ItemUseStatus.Ready) return new(DrugUseStatus.NoItem);
            TakeRadiationDrug(radiationDrug, _gameTime, random);
            return new(DrugUseStatus.Ready, HitPoints: HitPoints);
        }
        if (_areas[item.Map].Items.ConsumeCarried(item.OwnerKey, item.Source.Key, 1) != ItemUseStatus.Ready) return new(DrugUseStatus.NoItem);
        int rolled = HealingDrugProfile.RollHealing(random), healed = Math.Min(rolled, _playerDamage);
        _playerDamage -= healed;
        TakeHealingPowderPenalty(_gameTime);
        return new(DrugUseStatus.Ready, rolled, healed, HitPoints);
    }

    // CE drug bonus stats on the player's SPECIAL and the queued drug events that change them later (queue DRUG events).
    private readonly int[] _drugBonus = new int[7];
    private readonly List<SavedDrugEvent> _drugEvents = new();
    private const int TicksPerMinute = 600;

    /// <summary>The SPECIAL bonus stats drugs hold now (SPECIAL order).</summary>
    public IReadOnlyList<int> DrugBonus => _drugBonus.ToArray();
    /// <summary>Drug effects still to come, in due order: at <see cref="SavedDrugEvent.DueTick"/> the stat changes by the amount.</summary>
    public IReadOnlyList<SavedDrugEvent> DrugEvents => _drugEvents.OrderBy(e => e.DueTick).ThenBy(e => e.Stat).ToArray();

    /// <summary>
    /// CE item_d_take_drug → _perform_drug_effect for the powder's third effect: PE −1 now (a bonus stat) and its +1 queued
    /// 360 minutes after <paramref name="takenAt"/>. The amounts are the pinned PRO's (HealingDrugProfile.Matches).
    /// </summary>
    private void TakeHealingPowderPenalty(long takenAt)
    {
        _drugBonus[HealingDrugProfile.PenaltyStat] += HealingDrugProfile.PenaltyAmount;
        _drugEvents.Add(new SavedDrugEvent(HealingDrugProfile.Pid, HealingDrugProfile.PenaltyStat, HealingDrugProfile.RestoreAmount,
            takenAt + (long)HealingDrugProfile.RestoreMinutes * TicksPerMinute));
    }

    /// <summary>Applies the drug events due by <paramref name="now"/> (CE queue processing as game time passes).</summary>
    private void ProcessDrugEvents(long now)
    {
        foreach (SavedDrugEvent due in _drugEvents.Where(e => e.DueTick <= now).OrderBy(e => e.DueTick).ToArray())
        {
            _drugEvents.Remove(due);
            if (due.Stat is RadiationRules.ResistanceStat or RadiationRules.CurrentRadiationStat) RadiationDrugEffect(due.Stat, due.Amount, immediate: false);
            else _drugBonus[due.Stat] += due.Amount;
        }
        ProcessWithdrawal(now);
    }

    private void ResetDrugs() { Array.Clear(_drugBonus); _drugEvents.Clear(); _radiationResistanceBonus = 0; ResetRadAwayAddiction(); }

    private SavedDrugs? CaptureDrugs() => _drugBonus.All(b => b == 0) && _drugEvents.Count == 0 && !_radAwayAddicted ? null
        : new SavedDrugs(_drugBonus.ToArray(), DrugEvents.ToArray(), _radAwayAddicted ? true : null, _withdrawal);

    /// <summary>
    /// Checkpoint drug state: only Healing Powder effects exist, so every bonus must be the PE penalty its pending reversals
    /// will undo (−1 per dose), each due within 360 minutes of the save's clock.
    /// </summary>
    private void RestoreDrugs(SavedDrugs? saved)
    {
        ResetDrugs();
        if (saved == null) return;
        if (saved.Bonus is not { Length: 7 } || saved.Events == null || saved.Events.Any(e => e == null))
            throw new InvalidDataException("Checkpoint drug state is malformed.");
        long Within(int minutes) => _gameTime + minutes * TicksPerMinute;
        // Healing Powder's PE reversal; RadAway's delayed rads and Rad-X's resistance reversals (KLA-001 slice 29).
        bool Known(SavedDrugEvent e) => e.DueTick > _gameTime && e switch
        {
            { Pid: HealingDrugProfile.Pid, Stat: 1, Amount: 1 } => e.DueTick <= Within(360),
            { Pid: RadiationDrugProfile.RadAwayPid, Stat: RadiationRules.CurrentRadiationStat, Amount: -50 } => e.DueTick <= Within(120),
            { Pid: RadiationDrugProfile.RadAwayPid, Stat: RadiationRules.CurrentRadiationStat, Amount: -75 } => e.DueTick <= Within(240),
            { Pid: RadiationDrugProfile.RadXPid, Stat: RadiationRules.ResistanceStat, Amount: -25 } => e.DueTick <= Within(2880),
            _ => false,
        };
        int powders = saved.Events.Count(e => e.Pid == HealingDrugProfile.Pid);
        var radAway = saved.Events.Where(e => e.Pid == RadiationDrugProfile.RadAwayPid).ToArray();
        if (saved.Events.Any(e => !Known(e)) || saved.Bonus.Where((b, i) => i != 1 && b != 0).Any() || saved.Bonus[1] != -powders
            || radAway.Count(e => e.Amount == -50) > radAway.Count(e => e.Amount == -75))
            throw new InvalidDataException("Checkpoint drug state does not match the supported drugs' timed effects.");
        saved.Bonus.CopyTo(_drugBonus, 0);
        _drugEvents.AddRange(saved.Events);
        // Rad-X's bonus is what its queued reversals will take back.
        _radiationResistanceBonus = -saved.Events.Where(e => e.Pid == RadiationDrugProfile.RadXPid).Sum(e => e.Amount);
        RestoreRadAwayAddiction(saved.RadAwayAddicted == true, saved.Withdrawal);
    }
    /// <summary>Whether <see cref="UseDrug"/> would take the item now; changes nothing.</summary>
    public DrugUseStatus CanUseDrug(CarriedItem item, bool moving)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (InCombat) return DrugUseStatus.InCombat;
        if (moving) return DrugUseStatus.Busy;
        if (!_areas.TryGetValue(item.Map, out WorldArea? area)
            || area.Items.Carried.SingleOrDefault(c => c.OwnerKey == item.OwnerKey && c.Source.Key == item.Source.Key) is not { Quantity: > 0 } carried)
            return DrugUseStatus.NoItem;
        Prototype? prototype = area.Items.PrototypeOf(carried.Source);
        return HealingDrugProfile.Supported(prototype) || RadiationDrugProfile.Supported(prototype) != null ? DrugUseStatus.Ready : DrugUseStatus.Unsupported;
    }
    private Prototype? CarriedPrototype(CarriedItem item) => _areas.TryGetValue(item.Map, out WorldArea? area)
        && area.Items.Carried.SingleOrDefault(c => c.OwnerKey == item.OwnerKey && c.Source.Key == item.Source.Key) is { } carried
        ? area.Items.PrototypeOf(carried.Source) : null;
}
