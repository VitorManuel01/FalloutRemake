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
        check("world cover reset discards geometry and area changes cannot borrow another map profile", () =>
        {
            var world = World(); Configure(world, true, Profile());
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 126 && world.CombatCoverSourceCount == 0,
                "Other map has no borrowed geometry.");
            world.Reset(); Assert(world.DirectionalCoverEnabled && world.CombatCoverSourceCount == 0, "Reset keeps choice but requires fresh geometry.");
            Assert(Configure(world, true, Profile()) && world.CombatCoverSourceCount == 1, "Rebuilt profile accepted.");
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
                foreach (string json in new[] { "{}", "{", "{\"Version\":2,\"DirectionalCoverEnabled\":true}",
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
