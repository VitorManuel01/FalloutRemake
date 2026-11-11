using System;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// The dude's sneak as a watcher meets it (CE isWithinPerception): Active is the Sneak mode (DUDE_STATE_SNEAKING), Working
/// the last sneak roll (dudeIsSneaking), Skill the dude's Sneak.
/// </summary>
public readonly record struct DudeSneak(bool Active, bool Working, int Skill)
{
    /// <summary>
    /// A watcher's reach against the dude: a working sneak quarters it, less one hex above 120 Sneak; a failed one leaves
    /// two thirds of it.
    /// </summary>
    public int Reach(int hexes) => !Active ? hexes : Working ? hexes / 4 - (Skill > 120 ? 1 : 0) : hexes * 2 / 3;
}

/// <summary>
/// CE sneakEventProcess: turning the mode on rolls Sneak at once (skillRoll, the critical die drawn from day 1) and queues
/// the next roll: 60 s after a success; after a failure the higher the skill the sooner (above 250: 10 s, 200: 12 s,
/// 170: 15 s, 135: 20 s, 100: 30 s, 80: 40 s, else 60 s).
/// </summary>
public static class SneakRules
{
    public const int SuccessTicks = 600;

    public static int RetryTicks(int skill) => skill > 250 ? 100 : skill > 200 ? 120 : skill > 170 ? 150 : skill > 135 ? 200 : skill > 100 ? 300 : skill > 80 ? 400 : 600;

    /// <summary>One sneak event at <paramref name="gameTime"/>: whether the sneak works and the ticks to the next event.</summary>
    public static (bool Working, int Wait) Check(int skill, int criticalChance, long gameTime, ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        SkillCheckResult roll = PercentileSkillCheck.Roll(Math.Clamp(skill, 0, 300), 0, Math.Clamp(criticalChance, 0, 100), CriticalRules.CriticalsAllowed(gameTime),
            () => random.Between(1, 100));
        bool working = roll.Outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess;
        return (working, working ? SuccessTicks : RetryTicks(skill));
    }

    /// <summary>
    /// CE _is_hit_from_front(attacker, defender), as attackCompute asks it for Silent Death: false when both face the same
    /// way or one direction apart (the blow lands on the back).
    /// </summary>
    public static bool HitFromFront(int attackerRotation, int defenderRotation) => Math.Abs(attackerRotation - defenderRotation) is not (0 or 1 or 5);
}
