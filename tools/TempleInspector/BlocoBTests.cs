using System;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class BlocoBTests
{
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(Action<string, Action> check)
    {
        check("Bloco B #1: HexWalker.RedirectTo redirects mid-step and at Progress 0 without position jump", () =>
        {
            MapDocument map = InitialGateTests.Fixture();
            var nav = HexNavigation.FromMap(map, 2);
            int start = 13728;
            var reach = nav.ReachableFrom(start);
            int destA = Enumerable.Range(0, 40000).Where(h => reach.Distance(h) == 5 && !nav.IsExit(h)).First();
            int destB = Enumerable.Range(0, 40000).Where(h => reach.Distance(h) == 4 && !nav.IsExit(h) && h != destA).Last();

            var walker = new HexWalker(nav, start);
            Assert(walker.WalkTo(destA).Status == RouteStatus.Ready && walker.Moving, "Initial WalkTo failed.");

            // Advance 0.09s -> Progress = 0.45 (mid-step between start and step1).
            walker.Advance(0.09);
            GroundPoint beforePos = walker.Position;
            double beforeProgress = walker.Progress;
            int committedNext = walker.NextHex;
            Assert(Math.Abs(beforeProgress - 0.45) < 1e-6 && walker.CurrentHex == start, "Expected Progress == 0.45 mid-step.");

            HexRoute redirect = walker.RedirectTo(destB);
            Assert(redirect.Status == RouteStatus.Ready, "Mid-step RedirectTo did not find valid route.");
            GroundPoint afterPos = walker.Position;
            Assert(Math.Abs(afterPos.X - beforePos.X) < 1e-9 && Math.Abs(afterPos.Z - beforePos.Z) < 1e-9,
                "Mid-step RedirectTo jumped marker position.");
            Assert(walker.NextHex == committedNext && walker.RemainingRoute[^1] == destB,
                "Mid-step RedirectTo dropped in-flight step or wrong new destination.");

            walker.Advance(0.11); // Completes first step cleanly (+0.55 => enters committedNext).
            int[] entered = walker.TakeEntered();
            Assert(entered.Length == 1 && entered[0] == committedNext, "First entered hex mismatch after redirect.");

            // Redirect cleanly back to NextHex alone while Moving.
            int nextAfterStep = walker.NextHex;
            HexRoute shortRedirect = walker.RedirectTo(nextAfterStep);
            Assert(shortRedirect.Status == RouteStatus.Ready && walker.RemainingRoute.Length == 1 && walker.NextHex == nextAfterStep,
                "RedirectTo NextHex did not truncate cleanly.");
            walker.Advance(10);
            Assert(!walker.Moving && walker.CurrentHex == nextAfterStep, "Truncated redirect did not settle at NextHex.");

            // Test Progress == 0 redirect + UpdateNavigation.
            Assert(walker.WalkTo(destA).Status == RouteStatus.Ready, "Second WalkTo failed.");
            Assert(walker.RedirectTo(destB).Status == RouteStatus.Ready && walker.CurrentHex == nextAfterStep && walker.Progress == 0,
                "Redirect at Progress == 0 did not swap route cleanly.");
            walker.UpdateNavigation(nav);
            Assert(walker.Moving && walker.RemainingRoute[^1] == destB, "UpdateNavigation broke compatible live route.");
            walker.Advance(20);
            Assert(!walker.Moving && walker.CurrentHex == destB, "Walker did not reach redirected destination destB.");
        });

        check("Bloco B #13: Cameron dynamically detours around blocking player and round-trips checkpoint", () =>
        {
            var (map, profile, world) = WorldTempleSpeechTests.Fixture(open: true);
            Assert(world.CommitTempleSpeech(WorldTempleSpeechTests.Plan(world, profile), moving: false) == TempleWorldStatus.Ready,
                "CommitTempleSpeech failed.");

            int[] canon = profile.Route(NpcDeparturePhase.ToGate);
            int blockerHex = canon[3];
            world.Current.Travel.Arrive(new(3, 2, blockerHex, 0));

            // Manual non-detour mode preserves legacy Occupied behavior when reaching canon[2] -> canon[3].
            Assert(world.StepTempleNpc(world.TempleToken, world.TempleRevision, false, allowDetour: false) == TempleWorldStatus.Ready,
                "First canonical step failed.");
            Assert(world.StepTempleNpc(world.TempleToken, world.TempleRevision, false, allowDetour: false) == TempleWorldStatus.Ready,
                "Second canonical step failed.");
            Assert(world.StepTempleNpc(world.TempleToken, world.TempleRevision, false, allowDetour: false) == TempleWorldStatus.Occupied,
                "Non-detour manual mode should report Occupied before stepping onto player.");

            // Dynamic detour mode steps while player walks (`moving: true`) and routes around blockerHex.
            bool sawDetour = false;
            WorldCheckpoint? detourSaved = null;
            for (int guard = 0; guard < 120 && world.TempleProgress!.Departure.Phase == NpcDeparturePhase.ToGate; guard++)
            {
                var info = world.InspectTempleNpcRoute(allowDetour: true);
                Assert(info.Status == TempleWorldStatus.Ready && !info.Tiles.Contains(blockerHex),
                    "InspectTempleNpcRoute failed to plan around blocking player.");
                TempleWorldStatus st = world.StepTempleNpc(world.TempleToken, world.TempleRevision, moving: true, allowDetour: true);
                Assert(st == TempleWorldStatus.Ready, $"Dynamic detour step failed: {st}");
                if (world.TempleProgress!.Departure.DetourHex != null)
                {
                    var activeInfo = world.InspectTempleNpcRoute();
                    Assert(activeInfo.Status == TempleWorldStatus.Ready && !activeInfo.Tiles.Contains(blockerHex),
                        "Active detour inspection should remain Ready without blockerHex.");
                }
                ActorLocation cameronLoc = profile.Location(world.TempleProgress!.Departure);
                Assert(cameronLoc.Hex != blockerHex, "Cameron stepped onto the player's occupied hex.");
                if (world.TempleProgress.Departure.DetourHex != null)
                {
                    sawDetour = true;
                    detourSaved ??= world.Capture("detour-catalog");
                }
            }

            Assert(sawDetour, "Expected Cameron to use at least one DetourHex while bypassing player.");
            Assert(world.TempleProgress!.Departure.Phase == NpcDeparturePhase.GateDelay,
                $"Expected Cameron to reach GateDelay after detour, got {world.TempleProgress.Departure.Phase}.");
            Assert(detourSaved != null, "Expected mid-detour snapshot to capture.");

            // Verify checkpoint encode/decode round-trip preserves DetourHex & DetourRotation and continues to Hidden.
            byte[] encoded = CheckpointFile.Encode(detourSaved!);
            WorldCheckpoint decoded = CheckpointFile.Decode(encoded);
            Assert(decoded.Temple!.Departure.DetourHex == detourSaved!.Temple!.Departure.DetourHex
                && decoded.Temple.Departure.DetourRotation == detourSaved.Temple.Departure.DetourRotation,
                "Checkpoint round-trip dropped DetourHex/DetourRotation.");

            WorldSession restored = WorldSession.Restore(id => id == 3 ? map : WorldTests.Map(id, 3), new[] { 3, 126 },
                decoded, "detour-catalog", templeProfile: _ => profile);
            Assert(restored.TempleProgress!.Departure.DetourHex == detourSaved.Temple.Departure.DetourHex,
                "WorldSession.Restore lost Cameron detour state.");

            // Continue live `world` from GateDelay through ToMiddle -> ToExit -> Hidden.
            Assert(world.AdvanceTempleNpcTime(TempleNpcDepartureProfile.DelayTicks, world.TempleToken, world.TempleRevision, moving: false).Status == TempleWorldStatus.Ready,
                "AdvanceTempleNpcTime failed at gate delay.");
            for (int guard = 0; guard < 120 && world.TempleProgress!.Departure.Phase != NpcDeparturePhase.Hidden; guard++)
            {
                TempleWorldStatus st = world.StepTempleNpc(world.TempleToken, world.TempleRevision, moving: false, allowDetour: true);
                Assert(st == TempleWorldStatus.Ready, $"Remaining departure failed: {st}");
            }
            Assert(world.TempleProgress!.Departure.Phase == NpcDeparturePhase.Hidden, "Cameron did not finish departure to Hidden.");
        });
    }
}
