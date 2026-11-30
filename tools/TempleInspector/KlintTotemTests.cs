using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>RPU acklint map_enter_p_proc: Klint's Skull Pole leaves the pass (21303) for the Temple's yard (19698) after the trial.</summary>
internal static class KlintTotemTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    // artemple: WorldTests' map 126 (back to the Temple) with the pole and Klint's script.
    static MapDocument Yard()
    {
        var map = WorldTests.Map(126, 3);
        var door = map.ObjectLayers[0].Objects[1];
        var pole = door with { Key = "map126:pole", Offset = 106, Subtype = 5,
            Header = door.Header with { Id = 3, Tile = KlintTotemProfile.From, Pid = KlintTotemProfile.Pid, Fid = 0x020003B9, Flags = 0 }, State = new Dictionary<string, int>() };
        return map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = map.ObjectLayers[0].Objects.Append(pole).ToArray(), DeclaredCount = 3 } },
            ScriptBindings = new[] { new ScriptBinding(50331650, 0, new(ScriptDialogueProfile.KlintProgram, "synthetic", 9106, "115F73FF77226BCFECFE947F645715E0BA6B8B7A0E9F4F8FF14ED4971D9D9ACC")) } };
    }
    static ScriptDialogueProfile Profile(bool verified) =>
        new(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(), _ => null, _ => null, _ => "Klint", _ => 4) { KlintTotemVerified = verified };

    // WorldTempleSpeechTests' Temple, accepted by Speech, then out through its exit to artemple.
    static WorldSession World(bool verified, bool passTrial)
    {
        var (temple, profile, _) = WorldTempleSpeechTests.Fixture();
        var gate = temple.ObjectLayers.Single(l => l.Elevation == 2).Objects.First();
        var world = new WorldSession(id => id == 3 ? temple : Yard(), new[] { 3, 126 }, templeProfile: _ => profile, scriptProfile: () => Profile(verified));
        world.Current.Doors.Toggle(gate.Key, FalloutGrid.Neighbor(19928, 2)!.Value, 2, false);
        if (passTrial)
        {
            int[] route = new[] { NpcDeparturePhase.ToGate, NpcDeparturePhase.ToMiddle, NpcDeparturePhase.ToExit }.SelectMany(profile.Route).ToArray();
            world.Current.Travel.Arrive(new(3, 2, Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(13728, d)!.Value).First(t => !route.Contains(t)), 0));
            world.CommitTempleSpeech(WorldTempleSpeechTests.Plan(world, profile), false);
        }
        world.Current.Travel.Arrive(new(3, 2, 28716, 0));
        Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 126, "Out to artemple.");
        return world;
    }
    static int PoleTile(WorldSession world) => world.EffectiveObject(126, world.Current.Map.AllObjects.Single(o => o.Key == "map126:pole")).Header.Tile;

    public static void Run(Action<string, Action> check)
    {
        check("acklint map_enter_p_proc: after the Temple trial Klint's Skull Pole stands at 19698, not 21303; blocks there, and a checkpoint keeps it", () =>
        {
            var world = World(verified: true, passTrial: true);
            var nav = world.Current.Doors.Navigation(0);
            Assert(world.KlintTotemMoved(126) && PoleTile(world) == KlintTotemProfile.To, "Moved.");
            Assert(!nav.Walkable(KlintTotemProfile.To) && nav.Walkable(KlintTotemProfile.From), "It blocks its new hex and frees the pass.");
            var restored = WorldSession.Restore(id => id == 3 ? WorldTempleSpeechTests.Fixture().Map : Yard(), new[] { 3, 126 },
                CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog",
                templeProfile: _ => WorldTempleSpeechTests.Fixture().Profile, scriptProfile: () => Profile(true));
            Assert(restored.CurrentMap == 126 && restored.KlintTotemMoved(126) && PoleTile(restored) == KlintTotemProfile.To, "Restored moved.");
        });
        check("acklint map_enter_p_proc: before the trial, or without the verified acklint.int, the Skull Pole stays at 21303", () =>
        {
            var before = World(verified: true, passTrial: false);
            Assert(!before.KlintTotemMoved(126) && PoleTile(before) == KlintTotemProfile.From && !before.Current.Doors.Navigation(0).Walkable(KlintTotemProfile.From), "Trial not passed.");
            var unverified = World(verified: false, passTrial: true);
            Assert(!unverified.KlintTotemMoved(126) && PoleTile(unverified) == KlintTotemProfile.From, "Unverified program.");
        });
    }
}
