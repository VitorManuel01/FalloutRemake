using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 29: CE radiation sickness (critter.cc). At every midnight (gameTimeEventProcess) a dude radiated since the
/// last check (CRITTER_RADIATED) rolls Endurance with the level's modifier; a failure worsens the level by one. A level above
/// the one already queued schedules a damage event 4–18 hours ahead. That event applies the level's penalties (bonus stats)
/// and queues their removal 7 days later; a new damage event first ends the pending one (its penalties come off). A primary
/// stat below 1, or no hit points left, kills the dude (misc.msg 1006).
/// </summary>
public static class RadiationRules
{
    public const int ResistanceStat = 31, CurrentRadiationStat = 37, HealingRateStat = 14;
    public const long TicksPerHour = 36000, TicksPerDay = 864000;
    public const int MaxLevel = 6;
    /// <summary>gRadiationEnduranceModifiers by level (none … fatal).</summary>
    public static readonly IReadOnlyList<int> EnduranceModifiers = new[] { 2, 0, -2, -4, -6, -8 };
    /// <summary>gRadiationEffectPenalties: row level − 1, columns ST PE EN CH IN AG, current HP, healing rate.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> Penalties = new IReadOnlyList<int>[]
    {
        new[] { 0, 0, 0, 0, 0, 0, 0, 0 },
        new[] { -1, 0, 0, 0, 0, 0, 0, 0 },
        new[] { -1, 0, 0, 0, 0, -1, 0, -3 },
        new[] { -2, 0, -1, 0, 0, -2, -5, -5 },
        new[] { -4, -3, -3, -3, -1, -5, -15, -10 },
        new[] { -6, -5, -5, -5, -3, -6, -20, -10 },
    };
    /// <summary>_critter_check_rads: rads above 99, 199, 399, 599 and 999 give levels 1–5.</summary>
    public static int Level(int rads) => rads > 999 ? 5 : rads > 599 ? 4 : rads > 399 ? 3 : rads > 199 ? 2 : rads > 99 ? 1 : 0;
}

/// <summary>
/// RadAway (PID 48) and Rad-X (PID 109) as read from their original PROs (same bytes in RPU and Vanilla): RadAway's stat 37
/// (current rads) −25 now, −50 after 120 minutes and −75 after 240; Rad-X's stat 31 (radiation resistance) +50 now, −25
/// after 1440 minutes and −25 after 2880. CE _perform_drug_effect: rads change through critterAdjustRadiation, the
/// resistance as a bonus stat.
/// </summary>
public static class RadiationDrugProfile
{
    public const int RadAwayPid = 48, RadXPid = 109;
    public sealed record Drug(int Pid, string Sha256, int Stat, int Immediate, int FirstMinutes, int First, int SecondMinutes, int Second);
    public static readonly Drug RadAway = new(RadAwayPid, "A58DFB8D393ED645B608C990F843ECA4F0AB0C5C1E3EA65A6C08FB9C19874473",
        RadiationRules.CurrentRadiationStat, -25, 120, -50, 240, -75);
    public static readonly Drug RadX = new(RadXPid, "42BD514E800EDD47BE5044A5C1E6093C422CA06A87BBE0CD0270F37B252430AA",
        RadiationRules.ResistanceStat, 50, 1440, -25, 2880, -25);

    public static Drug? Supported(Prototype? prototype)
    {
        Drug? drug = prototype?.Pid switch { RadAwayPid => RadAway, RadXPid => RadX, _ => null };
        if (drug == null || prototype is not { Type: 0, Subtype: DrugPrototypeData.Subtype, ScriptId: -1 }
            || prototype.Resource.Size != 125 || prototype.Resource.Sha256 != drug.Sha256) return null;
        var data = DrugPrototypeData.Read(prototype);
        int[] stats = data.Stats, now = data.Immediate, first = data.First, second = data.Second;
        return stats[0] == drug.Stat && stats[1] == -1 && stats[2] == -1 && now[0] == drug.Immediate
            && data.FirstDelayMinutes == drug.FirstMinutes && first[0] == drug.First
            && data.SecondDelayMinutes == drug.SecondMinutes && second[0] == drug.Second ? drug : null;
    }
}

/// <summary>A queued CE radiation event: at <see cref="DueTick"/> the level's penalties apply (or, healing, come off).</summary>
public sealed record SavedRadiationEvent([property: JsonRequired] long DueTick, [property: JsonRequired] int Level, [property: JsonRequired] bool Healing);
/// <summary>
/// Radiation sickness (optional, inside v14 under Combat): the CRITTER_RADIATED flag, the queued radiation events and the
/// clock the queue was last run to when it differs from the game clock (a fight's time).
/// </summary>
public sealed record SavedRadiationSickness([property: JsonRequired] bool Radiated, [property: JsonRequired] SavedRadiationEvent[] Events,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Clock = null);

public sealed partial class WorldSession
{
    private bool _radiated;
    private readonly List<SavedRadiationEvent> _radiationEvents = new();
    private long _radiationClock = CriticalRules.GameStartTicks;
    private readonly List<string> _radiationLines = new();
    private ICombatRandom? _radiationFallback;
    private int _radiationResistanceBonus;

    /// <summary>The Endurance rolls of the midnight checks. Unset, a session-local seeded sequence (CE's global generator).</summary>
    public ICombatRandom? RadiationRandom { get; set; }
    /// <summary>CRITTER_RADIATED: the dude took rads since the last midnight check.</summary>
    public bool Radiated => _radiated;
    /// <summary>Queued radiation events, in due order.</summary>
    public IReadOnlyList<SavedRadiationEvent> RadiationEvents => _radiationEvents.OrderBy(e => e.DueTick).ToArray();
    /// <summary>The radiation level whose penalties hold now (its healing event is queued), 0 for none.</summary>
    public int RadiationSicknessLevel => _radiationEvents.Where(e => e.Healing).Select(e => e.Level).DefaultIfEmpty(0).Max();
    /// <summary>Set when radiation sickness killed the dude (misc.msg 1006).</summary>
    public bool RadiationDeath { get; private set; }
    /// <summary>Rad-X's bonus to radiation resistance now (stat 31).</summary>
    public int RadiationResistanceDrugBonus => _radiationResistanceBonus;

    /// <summary>The log lines radiation and the radiation drugs printed since the last call (misc.msg, item.msg).</summary>
    public string[] TakeRadiationLines() { var lines = _radiationLines.ToArray(); _radiationLines.Clear(); return lines; }

    private IReadOnlyList<int> RadiationPenalty => RadiationSicknessLevel is int level and > 0 ? RadiationRules.Penalties[level - 1] : RadiationRules.Penalties[0];
    private int[] SpecialBonus()
    {
        var bonus = _drugBonus.ToArray();
        var penalty = RadiationPenalty;
        for (int i = 0; i < 6; i++) bonus[i] += penalty[i];
        return bonus;
    }
    private int HealingRateBonus => RadiationPenalty[7];

    private string GameText(string file, int id) => ScriptProfile()?.GameMessage(file, id) ?? $"[{file} {id}]";

    /// <summary>critterAdjustRadiation for a dose already reduced by the resistance: rads up and CRITTER_RADIATED set.</summary>
    internal void ExposeRadiation(int dose)
    {
        if (dose <= 0) return;
        _radiation = (int)Math.Min(int.MaxValue, (long)_radiation + dose);
        _radiated = true;
        if (dose >= 10) _radiationLines.Add(GameText("misc", 1007));
    }

    private void ResetRadiationSickness()
    {
        _radiated = false; _radiationEvents.Clear(); _radiationClock = CriticalRules.GameStartTicks; _radiationLines.Clear();
        RadiationDeath = false; _radiationResistanceBonus = 0;
    }

    /// <summary>
    /// Runs the radiation queue and the midnight checks from the last processed tick to <paramref name="now"/>, in time order.
    /// Returns true when the sickness killed the dude.
    /// </summary>
    private bool AdvanceRadiation(long now)
    {
        if (now <= _radiationClock) return RadiationDeath;
        ICombatRandom random = RadiationRandom ?? (_radiationFallback ??= new SeededCombatRandom(0x52414449415449UL));
        while (!RadiationDeath)
        {
            long midnight = (_radiationClock / RadiationRules.TicksPerDay + 1) * RadiationRules.TicksPerDay;
            SavedRadiationEvent? due = _radiationEvents.OrderBy(e => e.DueTick).FirstOrDefault();
            long next = Math.Min(midnight, due?.DueTick ?? long.MaxValue);
            if (next > now) break;
            _radiationClock = next;
            if (due != null && due.DueTick <= midnight) RadiationEvent(due);
            else CheckRads(random);
        }
        if (!RadiationDeath) _radiationClock = now;
        return RadiationDeath;
    }

    // _critter_check_rads (gameTimeEventProcess, every midnight).
    private void CheckRads(ICombatRandom random)
    {
        if (!_radiated) return;
        int queued = _radiationEvents.OrderBy(e => e.DueTick).Select(e => e.Level).LastOrDefault();
        int level = RadiationRules.Level(_radiation);
        if (random.Between(1, 10) > Sheet.Effective.Endurance + RadiationRules.EnduranceModifiers[level]) level++;
        if (level > queued)
            _radiationEvents.Add(new SavedRadiationEvent(_radiationClock + RadiationRules.TicksPerHour * random.Between(4, 18), level, false));
        _radiated = false;
    }

    // radiationEventProcess: a damage event ends the pending ones (a healing one heals now) and queues its own healing.
    private void RadiationEvent(SavedRadiationEvent due)
    {
        _radiationEvents.Remove(due);
        if (!due.Healing)
        {
            foreach (SavedRadiationEvent pending in _radiationEvents.OrderBy(e => e.DueTick).ToArray())
            {
                _radiationEvents.Remove(pending);
                if (pending.Healing) ProcessRads(pending.Level, healing: true);
            }
            _radiationEvents.Add(new SavedRadiationEvent(_radiationClock + 7 * RadiationRules.TicksPerDay, due.Level, true));
        }
        ProcessRads(due.Level, due.Healing);
    }

    // _process_rads: the message, the bonus stats (SPECIAL and healing rate follow the queued healing event) and current HP.
    private void ProcessRads(int level, bool healing)
    {
        if (level <= 0) return;
        _radiationLines.Add(GameText("misc", healing ? 3003 : 1000 + level - 1));
        int hp = RadiationRules.Penalties[level - 1][6] * (healing ? -1 : 1);
        _playerDamage = Math.Clamp(_playerDamage - hp, 0, MaxHitPoints);
        if (healing) return;
        int[] stats = Sheet.EffectiveUnclamped;
        if (stats.Take(6).Any(v => v < 1) || HitPoints <= 0)
        {
            RadiationDeath = true;
            _radiationLines.Add(GameText("misc", 1006));
        }
    }

    // _perform_drug_effect for the radiation drugs' stat: rads through critterAdjustRadiation, the resistance as a bonus stat.
    private void RadiationDrugEffect(int stat, int amount, bool immediate)
    {
        int before, after;
        if (stat == RadiationRules.CurrentRadiationStat)
        {
            before = _radiation;
            if (amount > 0) ExposeRadiation(amount - Sheet.RadiationResistance * amount / 100);
            else _radiation = Math.Max(0, _radiation + amount);
            after = _radiation;
        }
        else
        {
            before = Sheet.RadiationResistance;
            _radiationResistanceBonus += amount;
            after = Sheet.RadiationResistance;
        }
        string name = GameText("stat", 100 + stat);
        if (after != before) _radiationLines.Add(string.Format(GameText("item", after < before ? 2 : 1).Replace("%d", "{0}").Replace("%s", "{1}"), Math.Abs(after - before), name));
        else if (immediate) _radiationLines.Add(GameText("item", 10));
    }

    /// <summary>CE item_d_take_drug for RadAway / Rad-X: the immediate effect now, the two delayed ones on the drug queue.</summary>
    private void TakeRadiationDrug(RadiationDrugProfile.Drug drug, long takenAt, ICombatRandom random)
    {
        bool radAway = drug.Pid == RadiationDrugProfile.RadAwayPid;
        if (radAway) RestartRadAwayWithdrawal(takenAt);
        RadiationDrugEffect(drug.Stat, drug.Immediate, immediate: true);
        _drugEvents.Add(new SavedDrugEvent(drug.Pid, drug.Stat, drug.First, takenAt + (long)drug.FirstMinutes * TicksPerMinute));
        _drugEvents.Add(new SavedDrugEvent(drug.Pid, drug.Stat, drug.Second, takenAt + (long)drug.SecondMinutes * TicksPerMinute));
        // KLA-001 slice 30: RadAway's addiction roll (WorldRadAwayAddiction); Rad-X has no addiction chance.
        if (radAway) RollRadAwayAddiction(takenAt, random);
    }

    // KLA-001 slice 31: the fight already drew the addiction roll; the world replays it when the fight settles.
    private sealed class LoggedRoll : ICombatRandom
    {
        private int? _roll;
        public LoggedRoll(int? roll) => _roll = roll;
        public int Between(int min, int max)
        {
            if (_roll is not int roll || roll < min || roll > max)
                throw new InvalidOperationException("A fight's RadAway addiction roll does not match the world's addiction state.");
            _roll = null;
            return roll;
        }
    }

    private int CarriedRadiationDoses(int pid) => Carried.Where(c => c.Source.Header.Pid == pid
        && RadiationDrugProfile.Supported(_areas[c.Map].Items.PrototypeOf(c.Source)) != null).Sum(c => c.Quantity);

    private CarriedItem[] RadiationDrugsCarried(int pid) => Carried.Where(c => c.Source.Header.Pid == pid
            && RadiationDrugProfile.Supported(_areas[c.Map].Items.PrototypeOf(c.Source)) != null)
        .OrderBy(c => c.Map).ThenBy(c => c.OwnerKey, StringComparer.Ordinal).ThenBy(c => c.Source.Key, StringComparer.Ordinal).ToArray();

    /// <summary>The fight's radiation drugs can be paid by the carried units (checked before anything is applied).</summary>
    private bool RadiationDrugsAvailable(CombatSession fight, string playerId) =>
        new[] { RadiationDrugProfile.RadAwayPid, RadiationDrugProfile.RadXPid }.All(pid =>
            fight.Log.OfType<RadiationDrugUsed>().Count(u => u.CombatantId == playerId && u.Pid == pid) <= CarriedRadiationDoses(pid));

    // The fight's rads and radiation drugs reach the world in log order (a bite after RadAway is not undone by it).
    private void SettleFightRadiation(CombatSession fight, string playerId)
    {
        foreach (CombatEvent e in fight.Log)
        {
            if (e is RadiationExposure exposure) ExposeRadiation(exposure.Dose);
            else if (e is RadiationDrugUsed used && used.CombatantId == playerId)
            {
                CarriedItem dose = RadiationDrugsCarried(used.Pid).First();
                if (_areas[dose.Map].Items.ConsumeCarried(dose.OwnerKey, dose.Source.Key, 1) != ItemUseStatus.Ready)
                    throw new InvalidOperationException("A checked radiation drug could not be used up.");
                var drug = used.Pid == RadiationDrugProfile.RadAwayPid ? RadiationDrugProfile.RadAway : RadiationDrugProfile.RadX;
                TakeRadiationDrug(drug, Math.Max(used.GameTime, CriticalRules.GameStartTicks), new LoggedRoll(used.AddictionRoll));
            }
        }
    }

    /// <summary>The fight's view of the dude's radiation drugs: carried doses, addiction and its chance.</summary>
    private void BeginFightRadiationDrugs(CombatSession fight, CombatantState player)
    {
        player.RadAwayDoses = CarriedRadiationDoses(RadiationDrugProfile.RadAwayPid);
        player.RadXDoses = CarriedRadiationDoses(RadiationDrugProfile.RadXPid);
        fight.PlayerRadAwayAddicted = _radAwayAddicted;
        fight.PlayerRadAwayAddictionChance = RadAwayAddictionChance();
    }

    /// <summary>The dude's radiation resistance with the Rad-X taken during a fight on top (CE clamps the total to 0–95).</summary>
    private int FightRadiationResistance(CombatSession fight) =>
        Sheet.WithDerivedBonus(Sheet.HealingRateBonus, Sheet.RadiationResistanceBonus + fight.PlayerRadiationResistanceBonus).RadiationResistance;

    private SavedRadiationSickness? CaptureRadiationSickness() => !_radiated && _radiationEvents.Count == 0 ? null
        : new SavedRadiationSickness(_radiated, RadiationEvents.ToArray(), _radiationClock == _gameTime ? null : _radiationClock);

    private void RestoreRadiationSickness(SavedRadiationSickness? saved)
    {
        _radiated = false; _radiationEvents.Clear(); _radiationLines.Clear(); RadiationDeath = false;
        _radiationClock = _gameTime;
        if (saved == null) return;
        long clock = saved.Clock ?? _gameTime;
        if (saved.Events == null || saved.Events.Any(e => e == null) || clock > _gameTime || clock < CriticalRules.GameStartTicks
            || saved.Clock == _gameTime || !saved.Radiated && saved.Events.Length == 0)
            throw new InvalidDataException("Checkpoint radiation sickness is malformed.");
        var damage = saved.Events.Where(e => !e.Healing).ToArray();
        var heal = saved.Events.Where(e => e.Healing).ToArray();
        if (damage.Length > 1 || heal.Length > 1
            || saved.Events.Any(e => e.Level is < 1 or > RadiationRules.MaxLevel || e.DueTick <= clock)
            || damage.Any(e => e.DueTick > clock + 18 * RadiationRules.TicksPerHour)
            || heal.Any(e => e.DueTick > clock + 7 * RadiationRules.TicksPerDay)
            || damage.Length == 1 && heal.Length == 1 && damage[0].Level <= heal[0].Level)
            throw new InvalidDataException("Checkpoint radiation events do not match CE's radiation queue.");
        _radiated = saved.Radiated;
        _radiationEvents.AddRange(saved.Events);
        _radiationClock = clock;
    }
}
