using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

internal static partial class CombatTests
{
    private static void RunOverwatchChecks(Action<string, Action> check)
    {
        int origin = Tile(100, 100), start = Tile(100, 104), trigger = Tile(100, 103), destination = Tile(100, 102);
        var south = new OverwatchArc(2, 60);
        var north = new OverwatchArc(5, 60);
        CombatWeapon pistol = CombatWeapon.Primary("Pistol", WeaponPrototypeData.Read(Pistol()), rounds: 3);

        check("overwatch previews the AP reservation without using ammo, ending the turn or consuming RNG", () =>
        {
            var player = Player(origin, pistol);
            var enemy = AntAt(start);
            var dice = new Scripted();
            var session = new CombatSession(new[] { player, enemy }, Open(), dice, player.Id);
            var watch = CombatActionProposal.Overwatch(player.Id, south);
            int ap = player.ActionPoints, logCount = session.Log.Count;
            Assert(session.Preview(watch) is { Status: CombatActionStatus.Ready, ActionPointCost: 5 }
                && session.Active == player && player.ActionPoints == ap && player.Weapon.Rounds == 3
                && session.Log.Count == logCount, "The preview must be read-only.");
            Assert(session.Execute(CombatActionProposal.Overwatch(enemy.Id, north)).Status == CombatActionStatus.NotActive
                && session.Execute(CombatActionProposal.Overwatch(player.Id, new(6, 60))).Status == CombatActionStatus.InvalidTarget
                && session.Execute(CombatActionProposal.Overwatch(player.Id, new(2, 181))).Status == CombatActionStatus.InvalidTarget,
                "Invalid owner, direction or angle.");
            player.Weapon = pistol with { Rounds = 0 };
            Assert(session.Execute(watch).Status == CombatActionStatus.NoAmmo, "An unloaded pistol cannot be reserved.");
            player.Weapon = CombatWeapon.Unarmed();
            Assert(session.Execute(watch).Status == CombatActionStatus.OverwatchUnavailable, "Overwatch needs a single ranged shot.");
            player.Weapon = pistol;
            player.ActionPoints = 4;
            Assert(session.Execute(watch).Status == CombatActionStatus.NotEnoughActionPoints
                && session.Log.Count == logCount && session.Active == player && player.Weapon.Rounds == 3,
                "A refused reservation changed combat.");
            player.ActionPoints = ap;
            var armed = session.Execute(watch);
            Assert(armed.Events[0] == new OverwatchArmed(player.Id, south, 5)
                && armed.Events.OfType<TurnEnded>().Single() == new TurnEnded(player.Id, ap - 5, ap - 5)
                && session.Active == enemy && player.ActionPoints == ap - 5 && player.Weapon.Rounds == 3,
                "Only unreserved AP should contribute to AC.");
        });

        check("overwatch checks each walked hex, uses the reserved AP once and resumes the path after a miss", () =>
        {
            var player = Player(origin, pistol);
            var enemy = AntAt(start);
            var dice = new Scripted(100);
            var session = new CombatSession(new[] { player, enemy }, Open(), dice, player.Id);
            session.Execute(CombatActionProposal.Overwatch(player.Id, south));
            int ap = enemy.ActionPoints;
            int normalChance = CombatResolver.ToHit(player, AntAt(trigger)).Chance;
            var result = session.Execute(CombatActionProposal.MoveAlong(enemy.Id, new[] { trigger, destination }));
            var walks = result.Events.OfType<CombatantMoved>().ToArray();
            Assert(result.Events[0] == walks[0] && result.Events[1] == new OverwatchTriggered(player.Id, enemy.Id, trigger)
                && walks.Length == 2 && walks[0].To == trigger && walks[1].To == destination
                && result.Events[^1] == walks[1] && walks.Sum(e => e.ActionPointsSpent) == 2,
                "The walk must be reported on both sides of the reaction.");
            Assert(result.Events.OfType<AttackResolved>().Single() is { Hit: false, ActionPointsSpent: 5 } shot
                && shot.Chance == Math.Max(5, normalChance - 15) && player.ActionPoints == 2
                && result.Events.OfType<AmmoSpent>().Single() == new AmmoSpent(player.Id, 1, 2)
                && dice.Left == 0 && session.Active == enemy && enemy.ActionPoints == ap - 2,
                "A miss must spend one round, use reaction odds and preserve the mover's turn.");
            Assert(session.Execute(CombatActionProposal.Move(enemy.Id, trigger)).Events.All(e => e is not OverwatchTriggered)
                && player.Weapon.Rounds == 2, "A spent reserve cannot react again.");
        });

        check("overwatch requires a hostile target, cone, range and clear line of fire", () =>
        {
            foreach ((OverwatchArc arc, CombatWeapon weapon, HexNavigation nav) in new[]
            {
                (north, pistol, Open()),
                (south, pistol with { Range = 1 }, Open()),
                (south, pistol, Open(Blocker(Tile(100, 101), 3, 0x03000001, "wall")))
            })
            {
                var player = Player(origin, weapon);
                var enemy = AntAt(start);
                var session = new CombatSession(new[] { player, enemy }, nav, new Scripted(), player.Id);
                session.Execute(CombatActionProposal.Overwatch(player.Id, arc));
                Assert(session.Execute(CombatActionProposal.Move(enemy.Id, trigger)).Events.Single() is CombatantMoved
                    && player.Weapon.Rounds == 3, "An ineligible hex triggered a reaction.");
            }

            var watcher = Player(origin, pistol);
            var ally = OverwatchFighter("ally", start, 0, CombatWeapon.Unarmed(), sequence: 9);
            var foe = AntAt(Tile(104, 104));
            var fight = new CombatSession(new[] { watcher, ally, foe }, Open(), new Scripted(), watcher.Id);
            fight.Execute(CombatActionProposal.Overwatch(watcher.Id, south));
            Assert(fight.Execute(CombatActionProposal.Move(ally.Id, trigger)).Events.Single() is CombatantMoved
                && watcher.Weapon.Rounds == 3, "An ally crossed the cone.");
        });

        check("overwatch misses lock movement undo for the rest of either player-controlled turn", () =>
        {
            foreach (bool party in new[] { false, true })
            {
                var watcher = OverwatchFighter("watcher", origin, 1, pistol, sequence: 8);
                var mover = UndoMover(Tile(101, 104), party);
                CombatantState[] fighters = party ? new[] { Player(Tile(85, 100)), mover, watcher } : new[] { mover, watcher };
                var session = new CombatSession(fighters, Open(), new Scripted(100), watcher.Id);
                session.Execute(CombatActionProposal.Overwatch(watcher.Id, south));
                PassTurnTo(session, mover);
                int[] path = { start, trigger, destination };
                var result = session.Execute(CombatActionProposal.MoveAlong(mover.Id, path));
                Assert(result.Events.OfType<AttackResolved>().Single().Hit == false
                    && session.Active == mover && mover.Hex == destination, "The controlled mover must finish the route after the miss.");
                var undo = CombatActionProposal.UndoMove(mover.Id);
                Assert(session.Execute(undo).Status == CombatActionStatus.UndoUnavailable
                    && session.Execute(CombatActionProposal.Move(mover.Id, trigger)).Status == CombatActionStatus.Ready
                    && session.Preview(undo).Status == CombatActionStatus.UndoUnavailable, "The reaction must lock all undo until the next turn.");
                session.Execute(CombatActionProposal.EndTurn(mover.Id));
                PassTurnTo(session, mover);
                Assert(session.Execute(CombatActionProposal.Move(mover.Id, destination)).Status == CombatActionStatus.Ready
                    && session.Preview(undo).Status == CombatActionStatus.Ready, "The next turn must allow undo again.");
            }
        });

        check("overwatch respects measured body occlusion even when the classic firing line is clear", () =>
        {
            var point = FalloutGrid.HexCenter(Tile(100, 101));
            var volume = new CoverVolume(new(point.X, 1, point.Z), new(.3, 1, .3));
            var compound = new CompoundCoverProfile(new[]
            {
                new CompoundCoverSource("measured-wall", Tile(100, 101), 0, CoverHeight.Tall, new[] { volume }, (_, _) => true)
            });
            var player = Player(origin, pistol);
            var enemy = AntAt(start);
            var session = new CombatSession(new[] { player, enemy }, Open(), new Scripted(), player.Id,
                CriticalRules.GameStartTicks, cover: null, unawareFoes: null, isHazard: null, smartEndRules: false,
                joinPerceivingHostiles: null, compound);
            Assert(!session.LineOfFire.Blocked(player, enemy, out _) && compound.FullyOccludesBody(origin, trigger, 0),
                "The fixture must isolate the measured sight veto.");
            session.Execute(CombatActionProposal.Overwatch(player.Id, south));
            var result = session.Execute(CombatActionProposal.Move(enemy.Id, trigger));
            Assert(result.Events.Single() is CombatantMoved && player.Weapon.Rounds == 3, "Measured occlusion prevents the shot.");
        });

        check("overwatch paralyzing critical stops on the entered hex, spends remaining mobility and ends the turn", () =>
        {
            var player = Player(origin, pistol);
            var enemy = OverwatchFighter("enemy", start, 1, CombatWeapon.Unarmed(), sequence: 20);
            var next = AntAt(Tile(105, 104), "next");
            var dice = new Scripted(1, 1, 75, 5);
            var session = new CombatSession(new[] { player, enemy, next }, Open(), dice, player.Id, gameTime: CriticalRules.TicksPerDay);
            session.Execute(CombatActionProposal.Overwatch(player.Id, south));
            enemy.FreeMove = 2;
            var result = session.Execute(CombatActionProposal.MoveAlong(enemy.Id, new[] { trigger, destination }));
            Assert(result.Events.OfType<CombatantMoved>().Single() is { ActionPointsSpent: 0 } move
                && move.Path.SequenceEqual(new[] { trigger }) && enemy.Hex == trigger && enemy.Alive && enemy.Prone
                && enemy.ActionPoints == 0 && enemy.FreeMove == 0 && session.Active == next && dice.Left == 0,
                "The critical reaction must stop the path at its actual entry hex and yield the turn.");
        });

        check("overwatch resolves by Sequence and skips later shots if the first shot kills", () =>
        {
            var player = Player(origin, pistol);
            var ally = OverwatchFighter("ally", Tile(102, 100), 0, pistol, sequence: 20);
            var enemy = AntAt(Tile(101, 104), hp: 1);
            var session = new CombatSession(new[] { player, ally, enemy }, Open(), new Scripted(1, 5), player.Id);
            session.Execute(CombatActionProposal.Overwatch(player.Id, new(2, 120)));
            session.Execute(CombatActionProposal.Overwatch(ally.Id, new(2, 120)));
            int step = Tile(101, 103);
            var result = session.Execute(CombatActionProposal.MoveAlong(enemy.Id, new[] { step, Tile(101, 102) }));
            Assert(result.Events.OfType<OverwatchTriggered>().Single() == new OverwatchTriggered(ally.Id, enemy.Id, step)
                && result.Events.OfType<CombatantDied>().Single().KillerId == ally.Id
                && result.Events.OfType<CombatantMoved>().Single().To == step
                && session.Turn.Over && player.Weapon.Rounds == 3 && ally.Weapon.Rounds == 2,
                "The faster watcher fires first and prevents a second shot into the corpse.");
        });

        check("overwatch expires when its owner takes the next turn", () =>
        {
            var player = Player(origin, pistol);
            var enemy = AntAt(start);
            var session = new CombatSession(new[] { player, enemy }, Open(), new Scripted(), player.Id);
            session.Execute(CombatActionProposal.Overwatch(player.Id, south));
            session.Execute(CombatActionProposal.EndTurn(enemy.Id));
            Assert(session.Active == player && player.ActionPoints == player.Stats.MaxActionPoints, "AP must refill normally.");
            session.Execute(CombatActionProposal.EndTurn(player.Id));
            Assert(session.Execute(CombatActionProposal.Move(enemy.Id, trigger)).Events.Single() is CombatantMoved
                && player.Weapon.Rounds == 3, "The old reserve must expire.");
        });

        check("overwatch can span a round boundary but the watcher can fire only once per round", () =>
        {
            var player = Player(origin, pistol);
            var fast = OverwatchFighter("fast", Tile(101, 104), 1, CombatWeapon.Unarmed(), sequence: 20);
            var slow = OverwatchFighter("slow", Tile(99, 104), 1, CombatWeapon.Unarmed(), sequence: 4);
            var session = new CombatSession(new[] { player, fast, slow }, Open(), new Scripted(100, 100), player.Id);
            var watch = CombatActionProposal.Overwatch(player.Id, south);
            session.Execute(watch);
            session.Execute(CombatActionProposal.EndTurn(fast.Id));
            session.Execute(CombatActionProposal.EndTurn(slow.Id));
            Assert(session.Turn.Round == 2 && session.Execute(CombatActionProposal.Move(fast.Id, Tile(101, 103)))
                .Events.OfType<OverwatchTriggered>().Single().TargetId == fast.Id, "The first watch expires on the owner's turn.");
            session.Execute(CombatActionProposal.EndTurn(fast.Id));
            Assert(session.Execute(watch).Status == CombatActionStatus.Ready
                && session.Execute(CombatActionProposal.Move(slow.Id, Tile(99, 103))).Events.Single() is CombatantMoved
                && player.Weapon.Rounds == 2, "Rearming cannot allow a second shot in the same round.");
            session.Execute(CombatActionProposal.EndTurn(slow.Id));
            Assert(session.Turn.Round == 3 && session.Execute(CombatActionProposal.Move(fast.Id, Tile(101, 102)))
                .Events.OfType<OverwatchTriggered>().Single().TargetId == fast.Id && player.Weapon.Rounds == 1,
                "The new round must allow a reaction.");
        });

        check("overwatch self-inflicted critical failure does not end the mover's turn", () =>
        {
            var player = Player(start);
            var watcher = OverwatchFighter("watcher", origin, 1, pistol with { CriticalFailureType = 1 }, sequence: 20);
            var survivor = AntAt(Tile(105, 104));
            watcher.HitPoints = 1;
            var dice = new Scripted(100, 1, 100, 5);
            var session = new CombatSession(new[] { player, watcher, survivor }, Open(), dice, watcher.Id,
                gameTime: CriticalRules.TicksPerDay);
            session.Execute(CombatActionProposal.Overwatch(watcher.Id, south));
            var result = session.Execute(CombatActionProposal.MoveAlong(player.Id, new[] { trigger, destination }));
            Assert(result.Events.OfType<CombatantDied>().Single().CombatantId == watcher.Id
                && result.Events.All(e => e is not TurnEnded) && session.Active == player
                && player.Hex == destination && dice.Left == 0,
                "The dead off-turn shooter must not advance initiative.");
        });

        check("walking without a reaction preserves a previously queued lost turn", () =>
        {
            var player = Player(start);
            var enemy = AntAt(origin);
            var session = new CombatSession(new[] { player, enemy }, Open(), new Scripted(), player.Id);
            player.SetConditions(DamageFlags.LoseTurn);
            player.ActionPoints = 0;
            player.FreeMove = 1;
            var move = session.Execute(CombatActionProposal.Move(player.Id, trigger));
            Assert(move.Events.Single() is CombatantMoved { ActionPointsSpent: 0 }
                && session.Active == player && player.Conditions.HasFlag(DamageFlags.LoseTurn),
                "A normal step through Bonus Move must preserve the queued penalty.");
            session.Execute(CombatActionProposal.EndTurn(player.Id));
            var enemyEnd = session.Execute(CombatActionProposal.EndTurn(enemy.Id));
            Assert(enemyEnd.Events.OfType<TurnLost>().Single().CombatantId == player.Id && session.Active == enemy,
                "The queued penalty must skip the player's next turn.");
        });
    }

    private static CombatantState OverwatchFighter(string id, int hex, int team, CombatWeapon weapon, int sequence)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral) with { Sequence = sequence };
        return new CombatantState(id, id, null, team, false, hex, 0, stats, weapon, stats.MaxHitPoints) { Engaging = true };
    }
}
