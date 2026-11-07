using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>The Temple's spear traps (ATSrTrp/SprTrp spatial scripts): noticing, firing, disarming and checkpoints.</summary>
internal static class TrapTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Reject(Action action, string message) { try { action(); } catch (InvalidDataException) { return; } throw new Exception(message); }

    const int Start = 20101;
    // A straight walkable line from the start: the trap lies 3 hexes out, its spear flies from 6 hexes past it.
    static int Along(int steps) { int tile = Start; for (int i = 0; i < steps; i++) tile = FalloutGrid.Neighbor(tile, 1)!.Value; return tile; }
    static readonly TempleTrap Trap = new(0x01000004, 172, "scripts/atsrtrp0.int", Along(3), 0, 5, 4, Along(9));
    static TempleTrapProfile Profile(MapDocument map) => TempleTrapProfile.For(map.Prefix.Header.MapIndex == 3 ? new[] { Trap } : Array.Empty<TempleTrap>());

    static WorldSession World()
    {
        var world = new WorldSession(_ => WorldCombatTests.Map(), new[] { 3, 126 }, trapProfile: Profile);
        world.Current.Travel.Arrive(new(3, 0, Start, 0));
        return world;
    }
    static TrapResult Step(WorldSession world, int hex, params int[] rolls)
    {
        world.Current.Travel.Arrive(world.Location with { Hex = hex });
        return world.EnterTrapHex(new CombatTests.Scripted(rolls));
    }
    static WorldSession Load(WorldCheckpoint checkpoint) => WorldSession.Restore(_ => WorldCombatTests.Map(), new[] { 3, 126 }, checkpoint, "catalog", trapProfile: Profile);
    static WorldCheckpoint Saved(WorldSession world) => CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
    static TrapPlate Plate(WorldSession world) => world.Traps.Single().Plate;

    public static void Run(Action<string, Action> check)
    {
        check("spatial_p_proc notices a trap within PE and its radius: do_check(PE, min(0, PE - 2 x distance)) on a d10, which stops the walk", () =>
        {
            var world = World();
            Assert(world.PlayerStats().Special.Perception == 5 && FalloutGrid.Distance(Start, Trap.Tile) == 3, "PE 5, 3 hexes away.");
            Assert(Step(world, Start, 5) is { Events.Length: 0, Stop: false } && Plate(world) == TrapPlate.Hidden, "3 hexes: 5 - 1 = 4 to roll; a 5 misses it.");
            Assert(Step(world, Start, 4) is { Stop: true, Lethal: false } r && r.Events.Single() == new TrapEvent(TrapEventKind.Noticed, Trap.Sid) && Plate(world) == TrapPlate.Armed,
                "A 4 sees the raised plate.");
            Assert(Step(world, Along(1)) is { Events.Length: 0 }, "Found once: no more rolls.");
            var far = World();
            Assert(Step(far, Along(1), 6).Events.Length == 0 && Step(far, Along(1), 5).Events.Single().Kind == TrapEventKind.Noticed, "2 hexes: no penalty, a 5.");
        });
        check("stepping on the trap fires the spear: do_check(AG, 0) dodges it past by 3 hexes, else 1-4 damage through armor; it fires once", () =>
        {
            var world = World();
            int hp = world.HitPoints;
            TrapResult hit = Step(world, Trap.Tile, 6, 6, 3);
            Assert(hit.Events.Single() == new TrapEvent(TrapEventKind.Hit, Trap.Sid, 3, Trap.Tile) && !hit.Stop && world.HitPoints == hp - 3 && Plate(world) == TrapPlate.Sprung,
                "Not seen (a 6 on 5), not dodged (a 6 on AG 5): 3 damage, the plate sprung.");
            Assert(Step(world, Trap.Tile).Events.Length == 0 && world.HitPoints == hp - 3, "Its map variable is set: it never fires again.");
            var dodger = World();
            TrapResult dodged = Step(dodger, Trap.Tile, 6, 5);
            Assert(dodged.Events.Single() == new TrapEvent(TrapEventKind.Dodged, Trap.Sid, SpearLanding: Start) && dodger.HitPoints == hp,
                "A 5 dodges: the spear from 6 hexes past flies on 3 hexes beyond the player.");
            var seen = World();
            Step(seen, Start, 4);
            Assert(Step(seen, Trap.Tile, 6, 1).Events.Single().Kind == TrapEventKind.Hit, "Seen, then walked onto anyway: it still fires.");
        });
        check("a spear that would kill is reported without applying anything (the preview ends the game)", () =>
        {
            WorldCheckpoint saved = Saved(World());
            var hurt = Load(saved with { Combat = new SavedCombat(Array.Empty<DefeatedCritter>(), 0, 2) });
            hurt.Current.Travel.Arrive(new(3, 0, Start, 0));
            Assert(Step(hurt, Trap.Tile, 6, 6, 2) is { Lethal: true } && hurt.HitPoints == 2 && Plate(hurt) == TrapPlate.Hidden, "2 HP, 2 damage: lethal, nothing changed.");
        });
        check("Traps on the armed plate from beside it: roll_vs_skill success disarms it for 25 XP once, a failure leaves it, a critical failure sets it off", () =>
        {
            var world = World();
            Assert(world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.NoTrap, "Not found yet.");
            Step(world, Start, 4);
            Assert(world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.TooFar, "3 hexes away.");
            Step(world, Along(2));
            Assert(world.CanDisarmTrap(Trap.Sid, true) == TrapUseStatus.Busy && world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.Ready, "Beside it, standing.");
            Assert(world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(100), false).Events.Single().Kind == TrapEventKind.DisarmFailed && Plate(world) == TrapPlate.Armed,
                "A 100 fails (no critical die before day 1).");
            int xp = world.Experience;
            Assert(world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(1), false).Events.Single() == new TrapEvent(TrapEventKind.Disarmed, Trap.Sid, Experience: 25)
                && world.Experience == xp + 25 && world.TrapExperience == 25 && Plate(world) == TrapPlate.Disarmed && world.CanDisarmTrap(Trap.Sid, false) == TrapUseStatus.Inactive,
                "Disarmed: 25 XP.");
            Assert(Step(world, Trap.Tile).Events.Length == 0, "A disarmed trap does not fire.");
            var clumsy = World();
            clumsy.AdvanceTime((int)CriticalRules.TicksPerDay);
            Step(clumsy, Start, 4); Step(clumsy, Along(2));
            int hp = clumsy.HitPoints;
            var set = clumsy.DisarmTrap(Trap.Sid, new CombatTests.Scripted(100, 1, 6, 2), false);
            Assert(set.Events.Select(e => e.Kind).SequenceEqual(new[] { TrapEventKind.SetOff, TrapEventKind.Hit }) && set.Events[1].SpearLanding == Along(2)
                && clumsy.HitPoints == hp - 2 && Plate(clumsy) == TrapPlate.Sprung && clumsy.TrapExperience == 0, "Day 1: a 100 and a critical 1 set it off at the player.");
        });
        check("checkpoints keep each trap's found, sprung and disarmed state with its XP; forged rows are refused; fights leave the traps alone", () =>
        {
            var world = World();
            Step(world, Start, 4); Step(world, Along(2));
            world.DisarmTrap(Trap.Sid, new CombatTests.Scripted(1), false);
            WorldCheckpoint saved = Saved(world);
            Assert(saved.Traps!.Single() == new SavedTrap(3, Trap.Sid, Noticed: true, Disarmed: true), "Saved.");
            var restored = Load(saved);
            Assert(Plate(restored) == TrapPlate.Disarmed && restored.Experience == world.Experience, "Restored with its XP.");
            Assert(Saved(World()).Traps == null, "Untouched traps save nothing.");
            foreach (SavedTrap[] bad in new[]
            {
                Array.Empty<SavedTrap>(), new[] { new SavedTrap(3, 42, Noticed: true) }, new[] { new SavedTrap(3, Trap.Sid) },
                new[] { new SavedTrap(3, Trap.Sid, true, true, true) }, new[] { new SavedTrap(3, Trap.Sid, Disarmed: true) },
                new[] { new SavedTrap(3, Trap.Sid, Noticed: true), new SavedTrap(3, Trap.Sid, Sprung: true) }
            })
                Reject(() => Load(saved with { Traps = bad }), "Forged trap accepted.");
            var fighting = World();
            fighting.BeginCombat(WorldCombatTests.NearAnt(fighting), WorldCombatTests.Spear(), new Low());
            Assert(Step(fighting, Trap.Tile).Events.Length == 0, "In a fight the spatial scripts of the player's steps are not run here.");
        });
    }

    sealed class Low : ICombatRandom { public int Between(int min, int max) => min; }
}
