using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Backlog #19 (Bloco D): the world keeps running during a fight and perceiving creatures join its initiative.</summary>
internal static class BlocoDTests
{
    private const int AntPid = 0x0100017E;
    private const string Near = "map3:near-ant", Stalker = "map3:stalker-ant", Far = "map3:far-ant";
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    private static int Walk(int from, int direction, int steps)
    {
        for (int i = 0; i < steps; i++) from = FalloutGrid.Neighbor(from, direction)!.Value;
        return from;
    }

    // Wander rolls by range: first and next timers at their minimum, then a fixed direction and the longest walk.
    private sealed class WanderScript(int direction) : ICombatRandom
    {
        public int Calls { get; private set; }
        public int Between(int min, int max)
        {
            Calls++;
            return (min, max) switch
            {
                (0, 5) => direction,
                (1, 3) => 3,
                _ => min
            };
        }
    }

    private static (WorldSession World, int Player, int StalkerHex, int FarHex) World()
    {
        MapDocument baseMap = WorldTests.Map(3, 126);
        int player = baseMap.Prefix.Header.EnteringTile;
        int stalker = Walk(player, 1, 6), far = Walk(player, 4, 25);
        var objects = baseMap.ObjectLayers[0].Objects.Concat(new[]
        {
            CombatTests.Critter(Walk(player, 0, 1), AntPid, 6, 1, Near),
            CombatTests.Critter(stalker, AntPid, 6, 1, Stalker),
            CombatTests.Critter(far, AntPid, 6, 1, Far)
        }).ToArray();
        MapDocument map = baseMap with
        {
            ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } },
            Prototypes = new[] { CombatTests.AntPrototype() }
        };
        return (new WorldSession(_ => map, new[] { 3, 126 }), player, stalker, far);
    }

    // The player waits; the creatures in the fight take their turns. Stops when the fight ends or after the given rounds.
    private static void PassRounds(CombatSession fight, int rounds)
    {
        int target = fight.Turn.Round + rounds;
        for (int guard = 0; guard < 200 && !fight.Turn.Over && fight.Turn.Round < target; guard++)
        {
            if (fight.Active?.IsPlayer == true) fight.Execute(CombatActionProposal.EndTurn("player"));
            else CombatAi.TakeTurn(fight);
        }
    }

    public static void Run(Action<string, Action> check)
    {
        check("Bloco D #19: without the live-world option the fight freezes the world, as the original scripts do", () =>
        {
            var (world, _, stalkerHex, farHex) = World();
            var fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { Near }, "player"), WorldCombatTests.Spear(), new SeededCombatRandom(11));
            Assert(fight.WorldElapsed == null, "A fight without LiveWorldRandom handed its time to the world.");
            PassRounds(fight, 3);
            Assert(!fight.Log.OfType<WorldTimeElapsed>().Any() && !fight.Log.OfType<CombatantJoined>().Any(),
                "The world moved during a fight with the live-world option off.");
            Assert(world.EffectiveObject(3, world.Current.Map.ObjectLayers[0].Objects.Single(o => o.Key == Far)).Header.Tile == farHex
                && world.EffectiveObject(3, world.Current.Map.ObjectLayers[0].Objects.Single(o => o.Key == Stalker)).Header.Tile == stalkerHex,
                "A creature outside the fight walked with the live-world option off.");
        });

        check("Bloco D #19: a fight hands the world exactly 5 s per round, in proportional shares per turn", () =>
        {
            var (world, _, _, _) = World();
            world.LiveWorldRandom = new WanderScript(direction: 2);
            var fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { Near }, "player"), WorldCombatTests.Spear(), new SeededCombatRandom(11));
            Assert(fight.WorldElapsed != null, "LiveWorldRandom did not connect the fight to the world.");
            var shares = new List<(int Round, int Ticks)>();
            var inner = fight.WorldElapsed!;
            fight.WorldElapsed = (session, ticks) => { shares.Add((session.Turn.Round, ticks)); return inner(session, ticks); };
            long clockBefore = fight.GameTime;
            int roundBefore = fight.Turn.Round;
            PassRounds(fight, 3);
            int rounds = fight.Turn.Round - roundBefore;
            Assert(rounds >= 2 && !fight.Turn.Over, $"The fight did not run its rounds (rounds={rounds}, over={fight.Turn.Over}).");
            var completed = shares.Where(s => s.Round < fight.Turn.Round).GroupBy(s => s.Round).ToArray();
            Assert(completed.Length == rounds && completed.All(g => g.Sum(s => s.Ticks) == PoisonRules.CombatRoundTicks),
                $"A round did not hand the world exactly {PoisonRules.CombatRoundTicks} ticks: [{string.Join(" ", completed.Select(g => $"R{g.Key}={g.Sum(s => s.Ticks)}/{g.Count()}"))}].");
            Assert(completed.All(g => g.Count() >= 2), "The round's time reached the world in one block instead of per-turn shares.");
            Assert(fight.GameTime - clockBefore == (long)rounds * PoisonRules.CombatRoundTicks, "The fight's own clock changed with the live world.");
        });

        check("Bloco D #19: creatures outside the fight keep wandering, block where they now stand, and join once they perceive it", () =>
        {
            var (world, player, stalkerHex, farHex) = World();
            // Every wanderer walks 3 hexes in direction 4 per event: the stalker closes in on the player, the far ant walks off.
            world.LiveWorldRandom = new WanderScript(direction: 4);
            var fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { Near }, "player"), WorldCombatTests.Spear(), new SeededCombatRandom(11));
            Assert(!fight.Combatants.Any(c => c.Id == Stalker) && !fight.Log.OfType<CombatantJoined>().Any(),
                "The stalker was in the fight before any world time passed (place it farther away).");
            PassRounds(fight, 4);
            WorldTimeElapsed[] elapsed = fight.Log.OfType<WorldTimeElapsed>().ToArray();
            Assert(elapsed.Length > 0 && elapsed.All(e => e.Ticks > 0 && e.Wandered.Length > 0) && elapsed.All(e => !e.Wandered.Contains(Near)),
                "The fight's time did not reach the creatures outside it, or a fighter wandered.");
            MapObject farSource = world.Current.Map.ObjectLayers[0].Objects.Single(o => o.Key == Far);
            int farNow = world.EffectiveObject(3, farSource).Header.Tile;
            // Each share carries the hexes walked, step by step, so the view can animate the walk instead of teleporting.
            Assert(elapsed.All(e => e.Paths.Count == e.Wandered.Length && e.Wandered.All(k => e.Paths[k].Length > 0)),
                "A wanderer moved without the hexes it walked.");
            int farFrom = farHex;
            foreach (int[] farPath in elapsed.Where(e => e.Paths.ContainsKey(Far)).Select(e => e.Paths[Far]))
                foreach (int hex in farPath)
                {
                    Assert(Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(farFrom, d) == hex), $"The far ant's walk skips from {farFrom} to {hex}.");
                    farFrom = hex;
                }
            Assert(farFrom == farNow, $"The far ant's walked hexes end at {farFrom}, not where it stands ({farNow}).");
            Assert(farNow != farHex && elapsed.Any(e => e.Wandered.Contains(Far)), "The far ant did not wander during the fight.");
            CombatantJoined? joined = fight.Log.OfType<CombatantJoined>().FirstOrDefault(j => j.CombatantId == Stalker);
            Assert(joined != null && fight.Combatants.Any(c => c.Id == Stalker),
                $"The stalker walked into sight but did not join the fight (stalker now at {world.EffectiveObject(3, world.Current.Map.ObjectLayers[0].Objects.Single(o => o.Key == Stalker)).Header.Tile}, player {player}).");
            Assert(!fight.Combatants.Any(c => c.Id == Far), "The far ant joined the fight without perceiving it.");
            // The joiner takes its sorted place in the initiative order of the next round and acts there.
            PassRounds(fight, 2);
            Assert(fight.Turn.Over || fight.Turn.Order.Contains(Stalker), "The joiner never entered the initiative order.");
            Assert(fight.Log.OfType<TurnStarted>().Any(t => t.CombatantId == Stalker) || fight.Turn.Over, "The joiner never took a turn.");
            // The fight's navigation sees the far ant where it now stands, not where the fight opened.
            CombatantState dude = fight.Get("player");
            farNow = world.EffectiveObject(3, farSource).Header.Tile;
            Assert(farNow != farHex && fight.Movement.CritterAt(farNow, dude) && !fight.Movement.Passable(farNow, dude),
                "Combat movement does not see the wandered bystander on its new hex.");
            Assert(fight.Movement.Passable(farHex, dude) && !fight.Movement.CritterAt(farHex, dude),
                "Combat movement still blocks the hex the bystander left.");
            Assert(stalkerHex != joined!.Hex, "The joiner entered at its old hex instead of where it walked to.");
        });
    }
}
