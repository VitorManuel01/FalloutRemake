using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

public sealed partial class CombatSession
{
    private readonly record struct MovementPose(int Hex, int Rotation, int ActionPoints, int FreeMove)
    {
        public static MovementPose Capture(CombatantState actor) => new(actor.Hex, actor.Rotation, actor.ActionPoints, actor.FreeMove);
    }

    private readonly Stack<(MovementPose Before, MovementPose After)> _movementUndo = new();
    private readonly HashSet<string> _knownMovementOpponents = new(StringComparer.Ordinal);
    private bool _movementUndoLocked;

    internal void InvalidateMovementUndo()
    {
        _movementUndo.Clear();
        _movementUndoLocked = true;
    }

    private CombatActionPreview PreviewUndoMove(CombatantState actor)
    {
        if (!actor.IsPlayer || _movementUndoLocked || !_movementUndo.TryPeek(out var move)
            || move.After != MovementPose.Capture(actor) || !Movement.Passable(move.Before.Hex, actor))
            return CombatActionPreview.Refused(CombatActionStatus.UndoUnavailable, actor.ActionPoints);
        return new(CombatActionStatus.Ready, 0, move.Before.ActionPoints, Array.Empty<int>(), null, null);
    }

    private void UndoMove(CombatantState actor)
    {
        var (before, after) = _movementUndo.Pop();
        actor.Hex = before.Hex;
        actor.Rotation = before.Rotation;
        actor.ActionPoints = before.ActionPoints;
        actor.FreeMove = before.FreeMove;
        _log.Add(new CombatMoveUndone(actor.Id, after.Hex, before.Hex, before.ActionPoints - after.ActionPoints, before.FreeMove - after.FreeMove));
    }

    private bool RevealsOpponent(CombatantState player, int[] path)
    {
        var hidden = new List<CombatantState>();
        foreach (CombatantState foe in _combatants.Where(foe => foe.InFight && foe.Team != player.Team))
        {
            if (_knownMovementOpponents.Contains(foe.Id)) continue;
            if (PerceivesOpponent(player, foe, player.Hex, player.Rotation)) _knownMovementOpponents.Add(foe.Id);
            else hidden.Add(foe);
        }
        if (hidden.Count == 0) return false;
        int previous = player.Hex;
        foreach (int hex in path)
        {
            int rotation = OriginalStraightPath.RotationTo(previous, hex);
            if (hidden.Any(foe => PerceivesOpponent(player, foe, hex, rotation))) return true;
            previous = hex;
        }
        return false;
    }

    private bool PerceivesOpponent(CombatantState player, CombatantState foe, int hex, int rotation)
    {
        if (!CritterSight.WithinPerception(hex, rotation, false, player.Perception, foe.Hex, inCombat: true, default)) return false;
        var obstruction = LineOfFire.First(hex, foe.Hex, player, player, applyCover: false);
        return obstruction == null || obstruction.Combatant == foe;
    }
}
