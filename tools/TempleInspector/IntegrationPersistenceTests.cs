using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class IntegrationPersistenceTests
{
    private static void Assert(bool value, string message)
    {
        if (!value) throw new InvalidDataException(message);
    }

    public static void Run(Action<string, Action> check)
    {
        check("integrated v14 preserves Elder delivery and disarmed trap XP while registered cover remains an external opt-in", () =>
        {
            var source = ArroyoElderStateTests.SessionFixture().World;
            var maps = source.Areas.ToDictionary(a => a.Map.Prefix.Header.MapIndex, a => a.Map);
            var village = maps[4];
            const int rockHex = 20500;
            const string rockKey = "integration:cover";
            maps[4] = village with { ObjectLayers = village.ObjectLayers.Select(l => l.Elevation == 0
                ? l with { Objects = l.Objects.Append(CombatTests.Blocker(rockHex, 2, 0x02000001, rockKey)).ToArray() }
                : l).ToArray() };
            int trapHex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(source.Location.Hex, d)!.Value)
                .First(h => source.Current.Doors.Navigation(0).Walkable(h) && !source.Current.Doors.Navigation(0).IsExit(h));
            // Deliberate synthetic fixture: the trap is near the Elder, not a claimed original Arroyo trap.
            var trap = new TempleTrap(0x01000004, 172, "scripts/atsrtrp0.int", trapHex, 0, 5, 4, rockHex);
            var (_, temple, _) = WorldTempleSpeechTests.Fixture();
            WorldSession Load(WorldCheckpoint saved) => WorldSession.Restore(
                id => maps.GetValueOrDefault(id) ?? WorldTests.Map(id, 3), new[] { 3, 4, 126 }, saved, "catalog",
                templeProfile: _ => temple, arroyoProfile: _ => new ArroyoRewardProfile(),
                elderProfile: _ => new ArroyoElderStateProfile(),
                trapProfile: map => TempleTrapProfile.For(map.Prefix.Header.MapIndex == 4 ? new[] { trap } : Array.Empty<TempleTrap>()));
            var center = FalloutGrid.HexCenter(rockHex);
            var cover = new CombatCoverProfile(new[] { new CoverSurface(rockKey, rockHex, 0, CoverHeight.Low,
                new(center.X, .4, center.Z), new(.48, .4, .48)) });
            bool Enable(WorldSession world) => world.ConfigureCombatCover(true, 4, world.Current.Map.Source.Sha256, 0, cover);
            byte[] Bytes(WorldSession world) => CheckpointFile.Encode(world.Capture("catalog"));
            int Count(WorldSession world, int pid) => world.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity);

            var world = Load(source.Capture("catalog"));
            int initialXp = world.Experience;
            Assert(world.EnterTrapHex(new CombatTests.Scripted(1)).Events.Single().Kind == TrapEventKind.Noticed,
                "The integration fixture must discover its trap through the domain action.");
            Assert(world.DisarmTrap(trap.Sid, new CombatTests.Scripted(1), false).Events.Single().Kind == TrapEventKind.Disarmed,
                "Disarming must create real persistent state and XP.");
            world.CommitElderQuestDialogue(new[] { 11836, 17934 });
            byte[] beforeCover = Bytes(world);
            Assert(Enable(world) && world.CombatCoverSourceCount == 1 && beforeCover.SequenceEqual(Bytes(world)),
                "Opt-in and source registration must not change either persisted system.");

            for (int round = 0; round < 2; round++)
            {
                var checkpoint = CheckpointFile.Decode(Bytes(world));
                Assert(checkpoint.Version == 14 && checkpoint.ElderInventory == new SavedElderInventory(true)
                    && checkpoint.Traps?.Single() == new SavedTrap(4, trap.Sid, Noticed: true, Disarmed: true),
                    "Both fields must survive the merged v14 record, encoding and Capture argument order.");
                world = Load(checkpoint);
                Assert(!world.DirectionalCoverEnabled && world.CombatCoverSourceCount == 0,
                    "Restoration must not silently persist the separate local cover preference or geometry.");
                Assert(world.ElderItemsDelivered && !world.ElderItemsPending && Count(world, 41) == 152
                    && Count(world, 267) == 1 && world.CarriedWeight == 2
                    && world.Traps.Single().Plate == TrapPlate.Disarmed && world.TrapExperience == 25
                    && world.Experience == initialXp + 25,
                    "Repeated restore must retain the physical gift and trap state without duplicating items or XP.");
                Assert(world.CanDisarmTrap(trap.Sid, false) == TrapUseStatus.Inactive
                    && world.ClaimElderItems() == ItemTakeStatus.Unavailable,
                    "Restored actions must prevent a second disarm reward or gift claim.");
                byte[] restored = Bytes(world);
                Assert(Enable(world) && restored.SequenceEqual(Bytes(world)), "Reapplying local cover must remain outside JSON.");
            }
            world.Reset();
            Assert(world.DirectionalCoverEnabled && world.CombatCoverSourceCount == 0 && !world.ElderItemsDelivered
                && world.CarriedCount == 0 && world.TrapExperience == 0 && world.Capture("catalog").Traps == null
                && world.Capture("catalog").ElderInventory == null,
                "Reset must clear both persisted systems and old geometry while preserving only the external cover choice.");
        });
    }
}
