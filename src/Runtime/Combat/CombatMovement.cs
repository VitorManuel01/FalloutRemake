using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// Combat steps over the existing hex navigation: one AP per hex, six neighbors, no diagonal shortcuts.
/// Source blockers keep deciding passability, except the combatants' own source records: those move, so their
/// living positions block instead and a corpse's hex is free. Exit grids cannot be entered during combat.
/// </summary>
public sealed class CombatMovement
{
    public const int ActionPointsPerHex = 1;
    private readonly HexNavigation _navigation;
    private readonly IReadOnlyList<CombatantState> _combatants;
    private readonly HashSet<string> _combatantKeys;
    private readonly Func<int, bool> _isHazard;

    public CombatMovement(HexNavigation navigation, IReadOnlyList<CombatantState> combatants, Func<int, bool>? isHazard = null)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _combatants = combatants ?? throw new ArgumentNullException(nameof(combatants));
        _combatantKeys = combatants.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        _isHazard = isHazard ?? navigation.IsHazard;
        Bystanders = new CombatBystanders(navigation);
    }

    internal HexNavigation Navigation => _navigation;
    /// <summary>Map critters outside the fight that walked while it runs (backlog #19).</summary>
    internal CombatBystanders Bystanders { get; }
    internal void RegisterCombatant(string id) => _combatantKeys.Add(id);

    public bool IsHazard(int hex) => _isHazard(hex);

    public bool Passable(int hex, CombatantState mover) =>
        HexNavigation.Valid(hex) && !_navigation.IsExit(hex)
        && _navigation.BlockersAt(hex).All(b => _combatantKeys.Contains(b.Key) || Bystanders.Moved(b.Key))
        && !Bystanders.CritterAt(hex, _combatantKeys)
        && !_combatants.Any(c => c != mover && c.Alive && c.Elevation == mover.Elevation && c.Hex == hex);

    /// <summary>A critter (combatant or a map critter outside the fight) standing on the hex, which CE _obj_ai_blocking_at may step past.</summary>
    public bool CritterAt(int hex, CombatantState mover) =>
        _combatants.Any(c => c != mover && c.Alive && c.Elevation == mover.Elevation && c.Hex == hex)
        || _navigation.BlockersAt(hex).Any(b => b.FidType == 1 && !_combatantKeys.Contains(b.Key) && !Bystanders.Moved(b.Key))
        || Bystanders.CritterAt(hex, _combatantKeys);

    /// <summary>Passable once every critter on the hex is ignored: only walls, scenery, closed doors and exit grids count.</summary>
    public bool PassableIgnoringCritters(int hex, CombatantState mover) =>
        HexNavigation.Valid(hex) && !_navigation.IsExit(hex) && _navigation.BlockersAt(hex).All(b => b.FidType == 1 || _combatantKeys.Contains(b.Key));

    /// <summary>Whether the hexes form a walk from the mover's hex, one neighbor at a time, over passable hexes without crossing hazards mid-route.</summary>
    public bool Follows(CombatantState mover, int[] path)
    {
        ArgumentNullException.ThrowIfNull(mover); ArgumentNullException.ThrowIfNull(path);
        if (mover.Immobile || path.Length == 0 || _navigation.Elevation != mover.Elevation) return false;
        int previous = mover.Hex;
        for (int i = 0; i < path.Length; i++)
        {
            int hex = path[i];
            if (FalloutGrid.Distance(previous, hex) != 1 || !Passable(hex, mover)) return false;
            if (i < path.Length - 1 && IsHazard(hex)) return false;
            previous = hex;
        }
        return true;
    }

    /// <summary>Shortest path from the mover to the explicit target, excluding the start hex; avoids hazards except as the chosen target.</summary>
    public int[]? Path(CombatantState mover, int target) => Path(mover, t => t == target, allowHazardDestination: true);

    /// <summary>Shortest path to the first hex accepted by <paramref name="goal"/> (e.g. any hex within weapon reach), avoiding hazards.</summary>
    public int[]? Path(CombatantState mover, Func<int, bool> goal) => Path(mover, goal, allowHazardDestination: false);

    private int[]? Path(CombatantState mover, Func<int, bool> goal, bool allowHazardDestination)
    {
        ArgumentNullException.ThrowIfNull(mover); ArgumentNullException.ThrowIfNull(goal);
        if (_navigation.Elevation != mover.Elevation) return null;
        if (goal(mover.Hex)) return Array.Empty<int>();
        if (mover.Immobile) return null;
        var dist = new Dictionary<int, int>(128) { [mover.Hex] = 0 };
        var queue = new Queue<int>(128); queue.Enqueue(mover.Hex);
        int goalTile = -1;
        int goalDist = int.MaxValue;
        while (queue.TryDequeue(out int current))
        {
            int curDist = dist[current];
            if (curDist >= goalDist) break;
            if (current != mover.Hex && IsHazard(current)) continue;
            int nextDist = curDist + 1;
            for (int direction = 0; direction < 6; direction++)
            {
                if (FalloutGrid.Neighbor(current, direction) is not int next || dist.ContainsKey(next) || !Passable(next, mover)) continue;
                bool hazard = IsHazard(next);
                if (hazard && (!allowHazardDestination || !goal(next))) continue;
                dist[next] = nextDist;
                if (goal(next))
                {
                    if (goalTile < 0) { goalTile = next; goalDist = nextDist; }
                    continue;
                }
                if (!hazard && nextDist < goalDist) queue.Enqueue(next);
            }
        }
        if (goalTile < 0) return null;
        int[] full = HexNavigation.ReconstructStraightestPath(
            mover.Hex, goalTile, goalDist,
            t => dist.GetValueOrDefault(t, -1),
            t => t == mover.Hex || !IsHazard(t));
        return full[1..];
    }
}

public sealed partial class CombatSession
{
    private void Walk(CombatantState actor, int[] path)
    {
        MovementPose before = MovementPose.Capture(actor);
        if (actor.PlayerControlled && !_movementUndoLocked && RevealsOpponent(actor, path)) InvalidateMovementUndo();
        int walked = 0, segmentStart = 0, segmentFrom = actor.Hex, segmentCost = 0;
        const DamageFlags interruptsTurn = DamageFlags.KnockedOut | DamageFlags.KnockedDown | DamageFlags.LoseTurn;
        DamageFlags reactionInterruption = DamageFlags.None;
        var spatial = new List<CombatEvent>();

        void ReportWalk()
        {
            if (walked == segmentStart) return;
            int[] segment = path[segmentStart..walked];
            _log.Add(new CombatantMoved(actor.Id, segmentFrom, segment[^1], segment, segmentCost));
            _log.AddRange(spatial);
            spatial.Clear();
            segmentStart = walked;
            segmentFrom = actor.Hex;
            segmentCost = 0;
        }

        foreach (int hex in path)
        {
            if (!Movement.Passable(hex, actor)) break;
            int cost = actor.ActionPointsPerHex;
            int free = Math.Min(cost, actor.FreeMove);
            int spent = cost - free;
            if (spent > actor.ActionPoints) break;
            actor.Rotation = OriginalStraightPath.RotationTo(actor.Hex, hex);
            actor.Hex = hex;
            actor.FreeMove -= free;
            actor.ActionPoints -= spent;
            segmentCost += spent;
            walked++;

            bool stop = false;
            if (Entered != null)
            {
                (stop, int damage, CombatEvent[] events, bool rolled) = Entered(actor, hex);
                if (actor.PlayerControlled && (stop || damage > 0 || events.Length > 0 || rolled)) InvalidateMovementUndo();
                spatial.AddRange(events);
                if (damage > 0) actor.HitPoints = Math.Max(0, actor.HitPoints - damage);
                if (!actor.Alive)
                {
                    ReportWalk();
                    string killer = events.OfType<ToxicGooTriggered>().Any(e => e.Exposure.Damage > 0) ? GooKiller : TrapKiller;
                    _log.Add(new CombatantDied(actor.Id, killer, 0));
                    CheckOver();
                    break;
                }
            }

            DamageFlags beforeReaction = actor.Conditions;
            ReactToStep(actor, ReportWalk);
            reactionInterruption = actor.Conditions & (DamageFlags.CrippledLegs | interruptsTurn) & ~beforeReaction;
            if (reactionInterruption != DamageFlags.None)
            {
                actor.ActionPoints = 0;
                actor.FreeMove = 0;
                break;
            }
            if (stop || _over || !actor.InFight || actor.Hex != hex) break;
        }

        ReportWalk();
        if (_over) return;
        if (!actor.InFight || (reactionInterruption & interruptsTurn) != 0)
        {
            if ((reactionInterruption & DamageFlags.LoseTurn) != 0)
                actor.SetConditions(actor.Conditions & ~DamageFlags.LoseTurn);
            EndTurn(actor);
        }
        else if (actor.PlayerControlled)
        {
            if (actor.IsPlayer) RefreshPerceptionAndJoiners();
            if (walked != 0 && !_movementUndoLocked && !_over) _movementUndo.Push((before, MovementPose.Capture(actor)));
        }
    }
}
