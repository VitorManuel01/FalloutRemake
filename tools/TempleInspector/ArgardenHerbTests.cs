using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>PRL-02 argarden map_enter_p_proc herbs: first entry, the 24-hour respawn, the hex 24298 guard, pickup and save.</summary>
internal static class ArgardenHerbTests
{
    private static Prototype Herb(int pid) => CombatTests.Item(pid, 3, 122, 0, put => { put(44, 1); });
    internal static MapDocument Garden()
    {
        var map = WorldTests.Map(35, 4);
        return map with
        {
            MapProgram = new ResourceIdentity(ArgardenHerbProfile.Program, "synthetic", ArgardenHerbProfile.Size, ArgardenHerbProfile.Hash),
            Prefix = map.Prefix with { GlobalVariables = new int[8] },
            Prototypes = new[] { Herb(ArgardenHerbProfile.BrocPid), Herb(ArgardenHerbProfile.XanderPid) },
        };
    }
    private static ScriptDialogueProfile Profile(bool verified) => new(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(),
        _ => null, _ => null, _ => "Herb", _ => 4) { ArgardenVerified = verified };
    private static int Lying(WorldSession world, int pid) => world.GroundItems.Where(g => g.SourceMap == 35 && world.GroundSource(35, g.Item)?.Header.Pid == pid)
        .Sum(g => g.Item.Quantity);

    public static void Run(Action<string, Action> check)
    {
        check("PRL-02 argarden places 2–4 Broc and Xander herbs on the first entry, keeps a Broc at 24298, and respawns only after 24 hours", () =>
        {
            var garden = Garden(); var profile = Profile(true);
            MapDocument Load(int id) => id == 35 ? garden : WorldTests.Map(id, 35);
            var dice = new Queue<int>();
            var world = new WorldSession(Load, new[] { 3, 4, 35 }, 4, scriptProfile: () => profile) { ScriptRandom = (min, max) => dice.Dequeue() };
            // Broc: count 2 (18682 dir 0 dist 0, 23323 dir 0 dist 0); Xander: count 2 (28695 dir 0 dist 1, 18682 dir 0 dist 0).
            foreach (int v in new[] { 2, 0, 0, 0, 0, 2, 0, 1, 0, 0 }) dice.Enqueue(v);
            world.Current.Travel.Arrive(new(4, 0, 20100, 0));
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 35 && dice.Count == 0);
            Assert(Lying(world, ArgardenHerbProfile.BrocPid) == 3 && Lying(world, ArgardenHerbProfile.XanderPid) == 2
                && world.GroundItems.Any(g => g.Item.Place.Hex == ArgardenHerbProfile.GuardHex)
                && world.ScriptVariable(IntVariableScope.Map, ArgardenHerbProfile.CycleVariable, 35) == 18682 && world.Carried.Length == 0);
            // Leaving and coming back before 24 hours draws nothing (an empty dice queue would throw).
            world.Current.Travel.Arrive(new(35, 0, 20100, 0)); world.UseExit(false);
            world.Current.Travel.Arrive(new(4, 0, 20100, 0)); world.UseExit(false);
            Assert(world.CurrentMap == 35 && Lying(world, ArgardenHerbProfile.BrocPid) == 3);
            // Pick up the guard Broc, save, reload: the herbs on the floor and in the pack come back without a new draw.
            var guard = world.GroundItems.First(g => g.Item.Place.Hex == ArgardenHerbProfile.GuardHex);
            world.Current.Travel.Arrive(new(35, 0, ArgardenHerbProfile.GuardHex, 0));
            Assert(world.PickUp(guard.SourceMap, guard.Item, false) == ItemTakeStatus.Ready && world.Carried.Single().Quantity == 1);
            var restored = WorldSession.Restore(Load, new[] { 3, 4, 35 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4,
                scriptProfile: () => profile);
            Assert(CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog")))
                && Lying(restored, ArgardenHerbProfile.BrocPid) == 2 && restored.Carried.Single().Source.Header.Pid == ArgardenHerbProfile.BrocPid);
            // A day later the next entry draws again (count 2 Broc, 2 Xander) and the missing guard Broc is put back.
            world.AdvanceTime(ArgardenHerbProfile.RespawnTicks);
            world.Current.Travel.Arrive(new(35, 0, 20100, 0)); world.UseExit(false);
            foreach (int v in new[] { 2, 0, 0, 0, 0, 2, 0, 0, 0, 0 }) dice.Enqueue(v);
            world.Current.Travel.Arrive(new(4, 0, 20100, 0)); world.UseExit(false);
            Assert(dice.Count == 0 && Lying(world, ArgardenHerbProfile.BrocPid) == 2 + 2 + 1 && Lying(world, ArgardenHerbProfile.XanderPid) == 4);
        });
        check("PRL-02 without the verified argarden.int nothing grows, and the cycle and tile helpers follow the script", () =>
        {
            var garden = Garden();
            MapDocument Load(int id) => id == 35 ? garden : WorldTests.Map(id, 35);
            var world = new WorldSession(Load, new[] { 3, 4, 35 }, 4, scriptProfile: () => Profile(false)) { ScriptRandom = (_, _) => throw new Exception("No draw expected.") };
            world.Current.Travel.Arrive(new(4, 0, 20100, 0)); world.UseExit(false);
            Assert(world.CurrentMap == 35 && world.GroundItems.Length == 0);
            Assert(ArgardenHerbProfile.Next(0) == 18682 && ArgardenHerbProfile.Next(28695) == 18682 && ArgardenHerbProfile.Next(5) == 5
                && ArgardenHerbProfile.TileInDirection(20100, 0, 0) == 20100 && ArgardenHerbProfile.TileInDirection(20100, 0, 2) != 20100);
        });
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("argarden herb assertion failed."); }
}
