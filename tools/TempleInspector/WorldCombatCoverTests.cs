using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

internal static class WorldCombatCoverTests
{
    private const int RockHex = 20500;
    private const string RockKey = "map3:cover";
    private static MapDocument Map()
    {
        var map = WorldCombatTests.Map(); var layer = map.ObjectLayers[0];
        return map with { ObjectLayers = new[] { layer with { Objects = layer.Objects.Append(
            CombatTests.Blocker(RockHex, 2, 0x02000001, RockKey)).ToArray(), DeclaredCount = layer.Objects.Count() + 1 } } };
    }
    private static WorldSession World() => new(id => id == 3 ? Map() : WorldTests.Map(id, 3), new[] { 3, 126 });
    private static CombatCoverProfile Profile()
    {
        var p = FalloutGrid.HexCenter(RockHex);
        return new(new[] { new CoverSurface(RockKey, RockHex, 0, CoverHeight.Low, new(p.X, .4, p.Z), new(.48, .4, .48)) });
    }
    private static bool Configure(WorldSession world, bool enabled, CombatCoverProfile? profile = null) =>
        world.ConfigureCombatCover(enabled, world.CurrentMap, world.Current.Map.Source.Sha256, world.Location.Elevation, profile);
    private static CombatSession Begin(WorldSession world)
    {
        world.Current.Doors.Toggle("map3:door", 20301, 0, false);
        var weapon = new CombatWeapon("cover world fixture", null, WeaponAttackType.Ranged, 1, 1, DamageType.Normal, 10, 3, 0, DerivedCombatStats.SmallGuns);
        return world.BeginCombat(new(world.Location, new[] { "map3:near-ant" }, "player"), weapon, new CombatTests.Scripted(100, 100, 100));
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    public static void Run(Action<string, Action> check)
    {
        check("world cover requires explicit opt-in and reaches actual BeginCombat prediction", () =>
        {
            var world = World(); Assert(!world.DirectionalCoverEnabled, "Classic by default.");
            Assert(Configure(world, false, Profile()), "Registered while disabled.");
            var classic = Begin(world); Assert(!classic.CoverEnabled, "No policy in default fight."); world.AbandonCombat(); world.Reset();
            Assert(Configure(world, true, Profile()), "Enabled between fights.");
            var fight = Begin(world); var hit = fight.Preview(CombatActionProposal.Attack("player", "map3:near-ant"));
            Assert(fight.CoverEnabled && hit.Status == CombatActionStatus.Ready && hit.ToHit is { Cover: CoverKind.Half, CoverPenalty: 20, CoverArmorClassBonus: 10 },
                $"Measured low surface reaches world combat: {hit.Status}/{hit.ToHit?.Cover}.");
            var resolved = fight.Execute(CombatActionProposal.Attack("player", "map3:near-ant")).Events.OfType<AttackResolved>().Single();
            Assert(resolved.Chance == hit.ToHit!.Chance, "The world fight resolves the same protected chance it predicted.");
            Assert(!world.ConfigureCombatCover(false, 3, world.Current.Map.Source.Sha256, 0, null) && world.DirectionalCoverEnabled,
                "A live fight cannot change rules.");
        });
        check("world cover rejects foreign map hash elevation and unknown or displaced source atomically", () =>
        {
            var world = World(); var profile = Profile(); Assert(Configure(world, true, profile), "Initial profile.");
            Assert(!world.ConfigureCombatCover(false, 126, world.Current.Map.Source.Sha256, 0, null)
                && !world.ConfigureCombatCover(false, 3, "other hash", 0, null)
                && !world.ConfigureCombatCover(false, 3, world.Current.Map.Source.Sha256, 1, null), "Identity guards.");
            foreach (var s in new[] { profile.Surfaces[0] with { SourceKey = "unknown" }, profile.Surfaces[0] with { Hex = 20900 } })
                Assert(!Configure(world, false, new(new[] { s })), "Source identity and anchor guards.");
            Assert(world.DirectionalCoverEnabled && world.CombatCoverSourceCount == 1, "No partial state change.");
        });
        check("world cover replaces only its refined wall, preserves low cover and drops stale geometry", () =>
        {
            const int wallHex = 21111;
            const string wallKey = "map3:refined-wall";
            var map = Map();
            var layer = map.ObjectLayers[0];
            var wall = CombatTests.Blocker(wallHex, 3, 0x03000001, wallKey);
            map = map with { ObjectLayers = new[] { layer with { Objects = layer.Objects.Append(wall).ToArray(),
                DeclaredCount = layer.DeclaredCount + 1 } } };
            var world = new WorldSession(_ => map, new[] { 3 });
            var p = FalloutGrid.HexCenter(wallHex);
            var bounds = new CoverVolume(new(p.X, 1, p.Z), new(.3, 1, .3));
            var wallProfile = new CompoundCoverProfile(new[] {
                new CompoundCoverSource(wallKey, wallHex, 0, CoverHeight.Tall, new[] { bounds }, (_, _) => false) });
            var legacy = new CombatCoverProfile(Profile().Surfaces.Append(
                new(wallKey, wallHex, 0, CoverHeight.Tall, bounds.Center, bounds.HalfSize)));
            var binding = WorldCompoundCoverBinding.Create(world, 3, map.Source.Sha256, 0, wallProfile);
            byte[] checkpoint = CheckpointFile.Encode(world.Capture("cover catalog"));
            Assert(world.ConfigureCombatCover(true, 3, map.Source.Sha256, 0, legacy, binding)
                && world.CombatCoverSourceCount == 2 && checkpoint.SequenceEqual(CheckpointFile.Encode(world.Capture("cover catalog"))),
                "Refinement duplicated a source or changed checkpoint bytes.");
            var fight = Begin(world);
            Assert(fight.Preview(CombatActionProposal.Attack("player", "map3:near-ant"))
                    is { Status: CombatActionStatus.Ready, ToHit.Cover: CoverKind.Half },
                "Registering a wall removed the legacy low-cover behavior in a live fight.");
            world.AbandonCombat();
            var project = world.Current.Doors.ProjectObject;
            world.Current.Doors.ProjectObject = source => source.Key == wallKey
                ? source with { Header = source.Header with { Flags = HexNavigation.Hidden } }
                : project?.Invoke(source) ?? source;
            Assert(world.CombatCoverSourceCount == 1 && !world.ConfigureCombatCover(false, 3, map.Source.Sha256, 0, legacy, binding)
                && world.DirectionalCoverEnabled, "A stale wall registration should be withdrawn without affecting the other source or preference.");
        });
        check("world cover reset discards geometry and area changes cannot borrow another map profile", () =>
        {
            var world = World(); Configure(world, true, Profile());
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 126 && world.CombatCoverSourceCount == 0,
                "Other map has no borrowed geometry.");
            world.Reset(); Assert(world.DirectionalCoverEnabled && world.CombatCoverSourceCount == 0, "Reset keeps choice but requires fresh geometry.");
            Assert(Configure(world, true, Profile()) && world.CombatCoverSourceCount == 1, "Rebuilt profile accepted.");
        });
        check("experimental wall sight gates encounters and late joiners only when every body ray is covered", () =>
        {
            const string watcherKey = "map3:near-ant", wallKey = "map3:sight-wall";
            var map = WorldCombatTests.Map();
            var layer = map.ObjectLayers[0];
            var watcher = layer.Objects.Single(obj => obj.Key == watcherKey);
            const int playerHex = 20100;
            int wallHex = Enumerable.Range(0, 6).Select(direction => FalloutGrid.Neighbor(20500, direction)!.Value)
                .First(hex => !layer.Objects.Any(obj => obj.Header.Tile == hex)
                    && OriginalStraightPath.FirstBlocked(watcher.Header.Tile, playerHex, tile => tile == hex) == null);
            var roots = layer.Objects.Append(CombatTests.Blocker(wallHex, 3, 0x03000001, wallKey)).ToArray();
            map = map with { ObjectLayers = new[] { layer with { Objects = roots, DeclaredCount = roots.Length } } };
            var watcherPoint = FalloutGrid.HexCenter(watcher.Header.Tile);
            var playerPoint = FalloutGrid.HexCenter(playerHex);
            var volume = new CoverVolume(new((watcherPoint.X + playerPoint.X) / 2, 1, (watcherPoint.Z + playerPoint.Z) / 2), new(2, 1, 2));

            foreach (bool full in new[] { true, false })
            {
                var world = new WorldSession(_ => map, new[] { 3 });
                Assert(world.Current.Doors.Toggle("map3:door", 20301, 0, false) == DoorUseStatus.Ready
                    && world.FindEncounter(world.Location)?.InitiatorKey == watcherKey, "Classic observer must see through the open door.");
                var nav = world.Current.Doors.Navigation(0);
                int step = Enumerable.Range(0, 6).Select(direction => FalloutGrid.Neighbor(playerHex, direction)!.Value)
                    .First(hex => nav.Walkable(hex) && !nav.IsExit(hex) && CritterSight.Sees(watcher, 2, hex, nav));
                var stepPoint = FalloutGrid.HexCenter(step);
                var profile = new CompoundCoverProfile(new[] { new CompoundCoverSource(wallKey, wallHex, 0, CoverHeight.Tall, new[] { volume },
                    (_, rayEnd) => full || new GroundPoint(rayEnd.X, rayEnd.Z) == playerPoint || new GroundPoint(rayEnd.X, rayEnd.Z) == stepPoint) });
                var walls = WorldCompoundCoverBinding.Create(world, 3, map.Source.Sha256, 0, profile);
                Assert(world.ConfigureCombatCover(true, 3, map.Source.Sha256, 0, null, walls)
                    && (world.FindEncounter(world.Location) == null) == full
                    && world.FindManualEncounter(world.Location)!.UnawareKeys!.Contains(watcherKey) == full,
                    "Full geometry hides the player, while a clean body edge keeps them visible in both encounter paths.");
                if (!full)
                {
                    int away = (OriginalStraightPath.RotationTo(watcher.Header.Tile, playerHex) + 3) % 6;
                    var turned = watcher with { Header = watcher.Header with { Rotation = away } };
                    Assert(!CritterSight.Sees(turned, 2, playerHex, nav, default, profile)
                        && world.ToggleSneak(new CombatTests.Scripted(1)) == SneakToggleStatus.Ready
                        && world.Sneak.Working && world.FindEncounter(world.Location) == null
                        && world.ToggleSneak(new CombatTests.Scripted()) == SneakToggleStatus.Ready,
                        "A clear body edge must still pass facing, reach and the active Sneak roll.");
                }
                Assert(world.Current.Doors.Toggle("map3:door", 20301, 0, false) == DoorUseStatus.Ready && world.FindEncounter(world.Location) == null
                    && world.Current.Doors.Toggle("map3:door", 20301, 0, false) == DoorUseStatus.Ready,
                    "The opt-in must still respect a closed classic door.");
                var fight = world.BeginCombat(new(world.Location, new[] { "map3:far-ant" }, "player"), WorldCombatTests.Spear(), new CombatTests.Scripted());
                var moved = fight.Execute(CombatActionProposal.Move("player", step));
                Assert(moved.Status == CombatActionStatus.Ready && moved.Events.OfType<CombatantJoined>().Any(join => join.CombatantId == watcherKey) != full,
                    "Only a perceiving bystander may join on the player's step.");
            }
        });
        check("world cover stays outside campaign checkpoint bytes and restored sessions need the explicit local choice", () =>
        {
            var world = World(); byte[] before = CheckpointFile.Encode(world.Capture("cover catalog"));
            Configure(world, true, Profile()); Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture("cover catalog"))), "No checkpoint schema mutation.");
            var restored = WorldSession.Restore(id => id == 3 ? Map() : WorldTests.Map(id, 3), new[] { 3, 126 },
                CheckpointFile.Decode(before), "cover catalog");
            Assert(!restored.DirectionalCoverEnabled && Configure(restored, true, Profile()) && restored.CombatCoverSourceCount == 1,
                "Consumer reapplies independent preference and newly measured geometry.");
        });
        check("combat preference defaults off round trips separately and rejects ambiguous schema", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "fallout-cover-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(root, "combat.json");
            try
            {
                Assert(CombatPreferencesFile.Read(path) == CombatPreferences.Defaults, "Missing file is classic.");
                CombatPreferencesFile.Write(path, new(true)); Assert(CombatPreferencesFile.Read(path).DirectionalCoverEnabled, "Opt-in persisted.");
                // Version 2 adds the companions-by-AI choice; a version 1 file still reads with it off.
                CombatPreferencesFile.Write(path, new(false, true));
                Assert(CombatPreferencesFile.Read(path) == new CombatPreferences(false, true), "The companions-by-AI choice was not persisted.");
                Assert(CombatPreferencesFile.Decode(Encoding.UTF8.GetBytes("{\"Version\":1,\"DirectionalCoverEnabled\":true}")) == new CombatPreferences(true),
                    "A version 1 preference file was not read.");
                // Version 3 adds the automatic end of a fight (off by default); a version 2 file reads with it off.
                CombatPreferencesFile.Write(path, new(false, false, true));
                Assert(CombatPreferencesFile.Read(path) == new CombatPreferences(false, false, true), "The automatic end of a fight was not persisted.");
                Assert(CombatPreferencesFile.Decode(Encoding.UTF8.GetBytes("{\"Version\":2,\"DirectionalCoverEnabled\":false,\"CompanionsAutomated\":true}"))
                    == new CombatPreferences(false, true), "A version 2 preference file was not read.");
                CombatPreferencesFile.Write(path, new(true));
                foreach (string json in new[] { "{}", "{", "{\"Version\":2,\"DirectionalCoverEnabled\":true}",
                    "{\"Version\":2,\"DirectionalCoverEnabled\":true,\"CompanionsAutomated\":1}",
                    "{\"Version\":3,\"DirectionalCoverEnabled\":true,\"CompanionsAutomated\":true}",
                    "{\"Version\":3,\"DirectionalCoverEnabled\":true,\"CompanionsAutomated\":true,\"AutoEndCombat\":0}",
                    "{\"Version\":1,\"DirectionalCoverEnabled\":true,\"CompanionsAutomated\":true}",
                    "{\"Version\":1,\"DirectionalCoverEnabled\":\"true\"}", "{\"Version\":1,\"Version\":1,\"DirectionalCoverEnabled\":true}",
                    "{\"Version\":1,\"DirectionalCoverEnabled\":true,\"Other\":0}" })
                {
                    try { CombatPreferencesFile.Decode(Encoding.UTF8.GetBytes(json)); throw new Exception("Invalid preference accepted."); }
                    catch (InvalidDataException) { }
                }
                Assert(CombatPreferencesFile.Read(path).DirectionalCoverEnabled && Directory.GetFiles(root, "*.tmp").Length == 0,
                    "Rejected decode does not rewrite the prior file or leave temporary files.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        });
    }
}
