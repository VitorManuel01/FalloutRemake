using FalloutRemake.Geometry;
using FalloutRemake.Runtime.Combat;

internal static partial class CombatTests
{
    private static void RunMovementUndoChecks(Action<string, Action> check)
    {
        check("SAV-002 undoes the player's walks in reverse order and restores hex, facing, AP and free movement", () =>
        {
            int start = Tile(100, 100), middle = Tile(100, 101), end = Tile(101, 101);
            var player = Player(start);
            var fight = new CombatSession(new[] { player, AntAt(Tile(100, 104)) }, Open(), new Scripted(), "player");
            player.FreeMove = 1;
            int facing = player.Rotation, ap = player.ActionPoints;
            var undo = CombatActionProposal.UndoMove(player.Id);
            Assert(fight.Execute(undo).Status == CombatActionStatus.UndoUnavailable, "Empty turn history must refuse undo.");
            Assert(fight.Execute(CombatActionProposal.Move(player.Id, middle)).Status == CombatActionStatus.Ready, "First move failed.");
            int middleFacing = player.Rotation;
            Assert(fight.Execute(CombatActionProposal.Move(player.Id, end)).Status == CombatActionStatus.Ready, "Second move failed.");
            Assert(fight.Preview(undo).ActionPointsAfter == ap && player.Hex == end && player.ActionPoints == ap - 1,
                "Undo preview changed the actor or lost the refund.");
            Assert(fight.Execute(undo).Events.Single() is CombatMoveUndone { ActionPointsRestored: 1, FreeMoveRestored: 0 }
                && player.Hex == middle && player.Rotation == middleFacing && player.ActionPoints == ap && player.FreeMove == 0,
                "Undo must return to the state after the previous walk.");
            Assert(fight.Execute(undo).Events.Single() is CombatMoveUndone { ActionPointsRestored: 0, FreeMoveRestored: 1 }
                && player.Hex == start && player.Rotation == facing && player.ActionPoints == ap && player.FreeMove == 1,
                "Undo must restore free movement and the original pose exactly.");
            Assert(fight.Execute(undo).Status == CombatActionStatus.UndoUnavailable, "Undo refunded a walk twice.");
        });
        check("SAV-002 refused attacks preserve undo, while an executed attack disables it until the next turn", () =>
        {
            int start = Tile(100, 100), middle = Tile(100, 101);
            var player = Player(start);
            var ant = AntAt(Tile(100, 102));
            var fight = new CombatSession(new[] { player, ant }, Open(), new Scripted(100), "player");
            var undo = CombatActionProposal.UndoMove(player.Id);
            Assert(fight.Execute(CombatActionProposal.Move(player.Id, middle)).Status == CombatActionStatus.Ready, "Move failed.");
            Assert(fight.Execute(CombatActionProposal.Attack(player.Id, "missing")).Status == CombatActionStatus.InvalidTarget
                && fight.Preview(undo).Status == CombatActionStatus.Ready, "A refused attack disabled undo.");
            Assert(fight.Execute(CombatActionProposal.Attack(player.Id, ant.Id)).Status == CombatActionStatus.Ready, "Attack failed.");
            Assert(fight.Execute(CombatActionProposal.Move(player.Id, start)).Status == CombatActionStatus.Ready
                && fight.Execute(undo).Status == CombatActionStatus.UndoUnavailable, "A move after an attack became undoable.");
            fight.Execute(CombatActionProposal.EndTurn(player.Id));
            fight.Execute(CombatActionProposal.EndTurn(ant.Id));
            Assert(fight.Execute(CombatActionProposal.Move(player.Id, middle)).Status == CombatActionStatus.Ready
                && fight.Execute(undo).Status == CombatActionStatus.Ready, "The next player turn did not reset undo.");
        });
        check("movement undo locks on a spatial event, silent roll, damage, revelation or late opponent for either controlled actor", () =>
        {
            int start = Tile(100, 100), step = FalloutGrid.Neighbor(start, 0)!.Value;
            foreach (bool party in new[] { false, true })
            foreach (string effect in new[] { "trap", "silent roll", "item", "damage", "reveal", "join" })
            {
                if (party && effect == "item") continue;
                var mover = UndoMover(start, party);
                int foeHex = start;
                for (int i = 0; i < (effect == "reveal" ? 15 : 4); i++) foeHex = FalloutGrid.Neighbor(foeHex, 0)!.Value;
                var ant = AntAt(foeHex);
                mover.Rotation = (OriginalStraightPath.RotationTo(start, ant.Hex) + 3) % 6;
                CombatantState[] fighters = party ? new[] { Player(Tile(85, 100)), mover, ant } : new[] { mover, ant };
                var fight = new CombatSession(fighters, Open(), new SeededCombatRandom(1), mover.Id);
                if (effect == "trap") fight.Entered = (_, _) => (true, 0, new CombatEvent[] { new TrapTriggered(mover.Id, 1, FalloutRemake.Runtime.TrapEventKind.Noticed, 0, null) }, true);
                if (effect == "silent roll") fight.Entered = (_, _) => (false, 0, Array.Empty<CombatEvent>(), true);
                Assert(fight.Execute(CombatActionProposal.Move(mover.Id, step)).Status == CombatActionStatus.Ready, $"Move failed for {mover.Id}, {effect}.");
                if (effect == "item") Assert(fight.SpendItemUseActionPoints(), "Item use failed.");
                if (effect == "damage") fight.ApplyExplosion(mover.Hex, 0, 1, 1);
                if (effect == "join") Assert(fight.TryJoinCombatant(AntAt(Tile(95, 100), "joined")), "Late join failed.");
                Assert(fight.Execute(CombatActionProposal.UndoMove(mover.Id)).Status == CombatActionStatus.UndoUnavailable
                    && mover.Hex == step, $"Undo survived {effect} for {mover.Id}.");
            }
        });
        check("CMP-001 movement undo restores only the active ally and resets across handoffs between turns", () =>
        {
            int start = Tile(100, 100), step = FalloutGrid.Neighbor(start, 0)!.Value;
            var dude = Player(Tile(97, 100));
            var ally = UndoMover(start, party: true);
            var ant = AntAt(FalloutGrid.Neighbor(step, 0)!.Value);
            ally.Rotation = 0;
            var fight = new CombatSession(new[] { dude, ally, ant }, Open(), new Scripted(100), ally.Id);
            var undo = CombatActionProposal.UndoMove(ally.Id);
            int ap = ally.ActionPoints, dudeAp = dude.ActionPoints, dudeHex = dude.Hex;
            Assert(fight.Execute(CombatActionProposal.Move(ally.Id, step)).Status == CombatActionStatus.Ready
                && fight.Preview(undo).ActionPointsAfter == ap && ally.ActionPoints == ap - 1, "The ally did not get his own refund preview.");
            Assert(fight.Execute(CombatActionProposal.UndoMove(dude.Id)).Status == CombatActionStatus.NotActive
                && fight.Execute(undo).Events.Single() == new CombatMoveUndone(ally.Id, step, start, 1, 0)
                && ally.Hex == start && ally.Rotation == 0 && ally.ActionPoints == ap && dude.ActionPoints == dudeAp && dude.Hex == dudeHex,
                "Undo altered the other fighter or lost the original pose.");
            Assert(fight.Execute(CombatActionProposal.Move(ally.Id, step)).Status == CombatActionStatus.Ready
                && fight.Execute(CombatActionProposal.Attack(ally.Id, ant.Id)).Status == CombatActionStatus.Ready
                && fight.Execute(undo).Status == CombatActionStatus.UndoUnavailable, "The ally could undo after an attack.");
            PassTurnTo(fight, dude);
            Assert(fight.Preview(CombatActionProposal.UndoMove(dude.Id)).Status == CombatActionStatus.UndoUnavailable, "The dude inherited the ally's history.");
            PassTurnTo(fight, ally);
            Assert(fight.Preview(undo).Status == CombatActionStatus.UndoUnavailable
                && fight.Execute(CombatActionProposal.Move(ally.Id, start)).Status == CombatActionStatus.Ready
                && fight.Execute(undo).Status == CombatActionStatus.Ready, "A fresh ally turn inherited history or a lock.");
        });
        check("SAV-002 can undo when an opponent already visible this turn comes back into view", () =>
        {
            int start = Tile(100, 100);
            int away = FalloutGrid.Neighbor(start, 3)!.Value;
            int foeHex = start;
            for (int i = 0; i < 15; i++) foeHex = FalloutGrid.Neighbor(foeHex, 0)!.Value;
            var player = Player(start);
            player.Rotation = 0;
            var fight = new CombatSession(new[] { player, AntAt(foeHex) }, Open(), new Scripted(), "player");
            Assert(fight.Execute(CombatActionProposal.Move(player.Id, away)).Status == CombatActionStatus.Ready
                && fight.Execute(CombatActionProposal.Move(player.Id, start)).Status == CombatActionStatus.Ready,
                "The walks out of and back into view failed.");
            var undo = CombatActionProposal.UndoMove(player.Id);
            Assert(fight.Execute(undo).Status == CombatActionStatus.Ready && player.Hex == away
                && fight.Execute(undo).Status == CombatActionStatus.Ready && player.Hex == start,
                "An opponent already visible at the start of the turn locked undo.");
        });
    }

    private static CombatantState UndoMover(int hex, bool party)
    {
        if (!party) return Player(hex);
        var stats = Player(hex).Stats;
        return new CombatantState("ally", "Companheiro", null, 0, false, hex, 0, stats, CombatWeapon.Unarmed(), stats.MaxHitPoints)
        { PartyMember = true };
    }

    private static void PassTurnTo(CombatSession fight, CombatantState next)
    {
        for (int i = 0; i < fight.Combatants.Count && fight.Active is { } current && current != next; i++)
            fight.Execute(CombatActionProposal.EndTurn(current.Id));
        Assert(fight.Active == next, $"Expected the turn of {next.Id}.");
    }
}
