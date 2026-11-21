using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

internal static class CompoundBindingTests
{
    const int Hex = 20500;
    static void Assert(bool value, string message) { if (!value) throw new InvalidDataException(message); }
    static void Reject(Action action)
    { try { action(); } catch (Exception e) when (e is ArgumentException or InvalidDataException) { return; } throw new InvalidDataException("Invalid binding accepted."); }
    static MapObject Rock(string key = "rock", int flags = 0, int type = 2) => CombatTests.Blocker(Hex, type, type << 24 | 1, key) with
        { Header = CombatTests.Blocker(Hex, type, type << 24 | 1, key).Header with { Flags = flags } };
    static WorldSession World(params MapObject[] objects)
    {
        var map = WorldTests.Map(3, 126); var layer = map.ObjectLayers[0];
        map = map with { ObjectLayers = new[] { layer with { Objects = layer.Objects.Concat(objects).ToArray(), DeclaredCount = layer.Objects.Length + objects.Length } } };
        return new(id => id == 3 ? map : WorldTests.Map(id, 3), new[] { 3, 126 });
    }
    static CompoundCoverSource Shape(string key = "rock", int hex = Hex, int elevation = 0, CoverHeight height = CoverHeight.Tall)
    {
        var p = FalloutGrid.HexCenter(hex);
        var boxes = height == CoverHeight.Tall ? new[] { new CoverVolume(new(p.X, .25, p.Z), new(.4, .25, .4)), new CoverVolume(new(p.X, 1.8, p.Z), new(.4, .2, .4)) }
            : new[] { new CoverVolume(new(p.X, .4, p.Z), new(.4, .4, .4)) };
        return new(key, hex, elevation, height, boxes);
    }
    static WorldCompoundCoverBinding Bind(WorldSession world, params CompoundCoverSource[] shapes) =>
        WorldCompoundCoverBinding.Create(world, 3, world.Current.Map.Source.Sha256, 0, new(shapes));

    static int Step(int hex, int direction, int count = 1)
    {
        for (int i = 0; i < count; i++) hex = FalloutGrid.Neighbor(hex, direction)!.Value;
        return hex;
    }

    static CombatantState[] Fighters(int from, int target)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral) with { CombatSkills = Enumerable.Repeat(80, 6).ToArray() };
        var pistol = CombatWeapon.Primary("pistol", WeaponPrototypeData.Read(CombatTests.Pistol()), rounds: 12);
        return new[] {
            new CombatantState("player", "Player", null, 0, true, from, 0, stats, pistol, stats.MaxHitPoints),
            new CombatantState("target", "Target", null, 1, false, target, 0, stats, pistol, stats.MaxHitPoints)
        };
    }

    public static void Run(Action<string, Action> check)
    {
        check("compound binding authenticates world map hash elevation and original root anchors without mutating preferences", () =>
        {
            var world = World(Rock()); var profile = new CompoundCoverProfile(new[] { Shape() });
            byte[] before = CheckpointFile.Encode(world.Capture("catalog"));
            var bound = Bind(world, Shape());
            Assert(bound.IsCurrent(world) && bound.CapturedSourceCount == 1 && bound.CapturedVolumeCount == 2 && !world.DirectionalCoverEnabled, "Binding registered a policy or lost a source.");
            Reject(() => WorldCompoundCoverBinding.Create(world, 126, world.Current.Map.Source.Sha256, 0, profile));
            Reject(() => WorldCompoundCoverBinding.Create(world, 3, "foreign", 0, profile));
            Reject(() => WorldCompoundCoverBinding.Create(world, 3, world.Current.Map.Source.Sha256, 1, profile));
            Reject(() => Bind(world, Shape("unknown"))); Reject(() => Bind(world, Shape(hex: Hex + 1))); Reject(() => Bind(world, Shape(elevation: 1)));
            Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))), "Read-only binding changed the world.");
        });
        check("compound binding never authenticates nested inventory records as placed roots", () =>
        {
            var child = Rock("nested"); var parent = Rock("parent") with { Inventory = new[] { new InventoryEntry(0, 1, child) }, InventoryCount = 1 };
            var world = World(parent);
            Reject(() => Bind(world, Shape("nested")));
        });
        check("compound binding follows CE shot flags and filters known hidden replaced or nonblocking sources", () =>
        {
            foreach (var flags in new[] { 0, HexNavigation.NoBlock, HexNavigation.ShootThru, HexNavigation.NoBlock | HexNavigation.ShootThru, HexNavigation.Hidden })
            {
                var world = World(Rock(flags: flags)); var bound = Bind(world, Shape());
                int expected = flags == HexNavigation.Hidden || flags == (HexNavigation.NoBlock | HexNavigation.ShootThru) ? 0 : 1;
                Assert(bound.CapturedSourceCount == expected && bound.InactiveSourceKeys.Count == 1 - expected, "CE flags were simplified incorrectly.");
            }
            var replaced = World(Rock()); replaced.Current.Doors.IsSceneryReplaced = key => key == "rock";
            Assert(Bind(replaced, Shape()).CapturedSourceCount == 0, "Replaced root retained phantom geometry.");
        });
        check("compound binding rejects critters and restricts low cover while accepting tall walls and multihex roots", () =>
        {
            Reject(() => Bind(World(Rock(type: 1)), Shape()));
            Reject(() => Bind(World(Rock(type: 3)), Shape(height: CoverHeight.Low)));
            Reject(() => Bind(World(Rock(flags: HexNavigation.Multihex)), Shape(height: CoverHeight.Low)));
            Assert(Bind(World(Rock(type: 3)), Shape()).CapturedSourceCount == 1, "Tall wall rejected.");
            Assert(Bind(World(Rock(flags: HexNavigation.Multihex)), Shape()).CapturedSourceCount == 1, "Tall primary multihex root rejected.");
            Reject(() => Bind(World(Rock(flags: HexNavigation.Multihex)), Shape(hex: FalloutGrid.Neighbor(Hex, 0)!.Value)));
            Reject(() => Bind(World(), Shape("map3:door", 20300, height: CoverHeight.Low)));
        });
        check("compound binding invalidates on door changes and rebind excludes an open door still blocking CE shots", () =>
        {
            var world = World(); var shape = Shape("map3:door", 20300);
            var closed = Bind(world, shape); Assert(closed.CapturedSourceCount == 1, "Closed door missing.");
            int adjacent = FalloutGrid.Neighbor(20300, 2)!.Value;
            Assert(world.Current.Doors.Toggle("map3:door", adjacent, 0, false) == DoorUseStatus.Ready, "Door did not open.");
            Assert(!closed.IsCurrent(world) && !closed.TryEvaluate(world, adjacent, 20300, out var stale) && stale.Kind == CoverKind.None, "Old door binding survived.");
            Assert(Bind(world, shape).CapturedSourceCount == 0, "Open door retained compound cover.");
            var open = world.Current.Doors.Get("map3:door")!;
            world.Current.Doors.ProjectDoor = key => key == "map3:door" ? open with { Flags = HexNavigation.NoBlock } : null;
            Assert(world.Current.Doors.Navigation(0).ShotBlockersAt(20300).Any(b => b.Key == "map3:door")
                && Bind(world, shape).CapturedSourceCount == 0, "Open door was treated as closed because it still stops CE shots.");
        });
        check("compound binding rejects inconsistent door state and forged navigation blocker identities", () =>
        {
            var world = World(Rock());
            var originalDoor = WorldTests.Map(3, 126).ObjectLayers[0].Objects[1];
            world.Current.Doors.ProjectDoor = key => key == "map3:door" ? new DoorState(originalDoor, HexNavigation.NoBlock, 0, false) : null;
            Reject(() => Bind(world, Shape()));
            world = World(Rock());
            world.Current.Doors.ProjectObject = o => o.Key == "rock" ? o with { Header = o.Header with { Id = o.Header.Id + 1 } } : o;
            Reject(() => Bind(world, Shape()));
        });
        check("compound binding refuses another session area or reset and detects fresh projected navigation state", () =>
        {
            var world = World(Rock()); var bound = Bind(world, Shape());
            Assert(!bound.IsCurrent(World(Rock())), "Foreign session reused binding.");
            world.Current.Doors.ProjectObject = o => o.Key == "rock" ? o with { Header = o.Header with { Flags = HexNavigation.Hidden } } : o;
            Assert(!bound.IsCurrent(world) && Bind(world, Shape()).CapturedSourceCount == 0, "Fresh projected state was ignored.");
            world.Current.Doors.ProjectObject = null;
            var inactive = World(Rock(flags: HexNavigation.Hidden)); var hidden = Bind(inactive, Shape());
            inactive.Current.Doors.ProjectObject = o => o.Key == "rock" ? o with { Header = o.Header with { Flags = 0 } } : o;
            Assert(!hidden.IsCurrent(inactive) && Bind(inactive, Shape()).CapturedSourceCount == 1, "An inactive registered source changed without invalidation.");
            var beforeReset = Bind(world, Shape()); world.Reset();
            Assert(!beforeReset.IsCurrent(world), "Reset token ignored.");
            var beforeTravel = Bind(world, Shape()); Assert(world.UseExit(false).Status == ExitStatus.Ready, "Travel failed.");
            Assert(!beforeTravel.IsCurrent(world), "Another active map borrowed geometry.");
        });
        check("compound binding rejects active projected rotation model or pixel offsets until geometry can be remeasured", () =>
        {
            foreach (var change in new Func<ObjectHeader, ObjectHeader>[] { h => h with { Rotation = 1 }, h => h with { Fid = h.Fid + 1 }, h => h with { X = 1 } })
            {
                var world = World(Rock()); var before = Bind(world, Shape());
                world.Current.Doors.ProjectObject = o => o.Key == "rock" ? o with { Header = change(o.Header) } : o;
                Assert(!before.IsCurrent(world), "Unchanged summary blocker hid a projected pose change.");
                Reject(() => Bind(world, Shape()));
                Assert(world.Current.Map.ObjectLayers[0].Objects.Last().Header.Rotation == 0, "Original pose changed.");
            }
        });
        check("compound bound evaluation preserves gaps and source counts and keeps inactive sources out", () =>
        {
            var world = World(Rock(), Rock("hidden", HexNavigation.Hidden)); var profile = new CompoundCoverProfile(new[] { Shape(), Shape("hidden") });
            var bound = WorldCompoundCoverBinding.Create(world, 3, world.Current.Map.Source.Sha256, 0, profile);
            int target = FalloutGrid.Neighbor(Hex, 3)!.Value, from = Hex;
            for (int i = 0; i < 4; i++) from = FalloutGrid.Neighbor(from, 0)!.Value;
            Assert(bound.CapturedSourceCount == 1 && bound.CapturedVolumeCount == 2 && profile.Sources.Count == 2
                && bound.TryEvaluate(world, from, target, out var hit) && hit.Kind == CoverKind.None, "Filtering filled gaps or mutated the registered profile.");
        });
        check("experimental compound cover keeps CE shot and movement blockers across a gap", () =>
        {
            var world = World(Rock());
            var binding = Bind(world, Shape());
            var fighters = Fighters(Step(Hex, 0, 4), Step(Hex, 3));
            var random = new CombatTests.Scripted();
            var fight = CombatSession.StartWithExperimentalCompoundCover(world, binding, fighters, random, "player");
            var attack = CombatActionProposal.Attack("player", "target");
            int ap = fighters[0].ActionPoints;
            Assert(fight.Preview(attack) is { Status: CombatActionStatus.AimBlocked, ToHit.Cover: CoverKind.None }
                && fight.Execute(attack).Status == CombatActionStatus.AimBlocked
                && fighters[0].ActionPoints == ap && fighters[0].Weapon.Rounds == 12,
                "The gap must leave the CE shot blocker and refusal intact.");
            Assert(fight.Preview(CombatActionProposal.Move("player", Hex)).Status == CombatActionStatus.Unreachable,
                "The compound adapter removed a CE movement blocker.");
        });
        check("experimental compound cover resolves distinct gaps, full cover and corners with explicit opt-in", () =>
        {
            int from = Step(Hex, 0, 5);
            var start = FalloutGrid.HexCenter(from);
            var target = FalloutGrid.HexCenter(Hex);
            double dx = start.X - target.X, dz = start.Z - target.Z, length = Math.Sqrt(dx * dx + dz * dz);
            int anchor = Enumerable.Range(0, 6).Select(d => Step(Hex, d)).First(hex =>
            {
                var p = FalloutGrid.HexCenter(hex);
                return (p.X - target.X) * dx + (p.Z - target.Z) * dz > 0
                    && OriginalStraightPath.FirstBlocked(from, Hex, candidate => candidate == hex, nodeStep: 32) == null;
            });
            var world = World(CombatTests.Blocker(anchor, 2, 0x02000001, "rock"));
            double x = target.X + .6 * dx / length, z = target.Z + .6 * dz / length;
            var foot = new CoverVolume(new(x, .25, z), new(.06, .25, .06));
            var top = new CoverVolume(new(x, 1.8, z), new(.06, .2, .06));
            var center = new CoverVolume(new(x, 1.1, z), new(.06, .2, .06));
            var edge = new CoverVolume(new(x - .22 * dz / length, 1.1, z + .22 * dx / length), new(.06, .2, .06));
            var proposal = CombatActionProposal.Attack("player", "target");
            var legacy = new CombatSession(Fighters(from, Hex), world.Current.Doors.Navigation(0), new CombatTests.Scripted(), "player");
            Assert(!legacy.CoverEnabled && legacy.Preview(proposal) is { Status: CombatActionStatus.Ready, ToHit.Cover: CoverKind.None },
                "Default combat was changed by the experimental profile.");
            foreach (var (kind, volumes) in new[] { (CoverKind.None, new[] { foot, top }),
                (CoverKind.Full, new[] { foot, top, center }), (CoverKind.Corner, new[] { foot, top, edge }) })
            {
                var fighters = Fighters(from, Hex);
                var binding = Bind(world, new CompoundCoverSource("rock", anchor, 0, CoverHeight.Tall, volumes));
                ICombatRandom random = kind == CoverKind.Corner ? new SeededCombatRandom(42) : new CombatTests.Scripted();
                var fight = CombatSession.StartWithExperimentalCompoundCover(world, binding, fighters, random, "player");
                var preview = fight.Preview(proposal);
                var cover = fight.CoverAt(fighters[0], fighters[1]);
                Assert(!fight.LineOfFire.Blocked(fighters[0], fighters[1], out _) && cover.Kind == kind
                    && preview.ToHit?.Cover == kind && cover.Sources.SequenceEqual(kind == CoverKind.None ? Array.Empty<string>() : new[] { "rock" }),
                    "Compound geometry or source identity differs between preview and the cover evaluator.");
                if (kind == CoverKind.Full)
                {
                    int ap = fighters[0].ActionPoints;
                    Assert(fight.Execute(proposal).Status == CombatActionStatus.AimBlocked && fighters[0].Weapon.Rounds == 12
                        && fighters[0].ActionPoints == ap, "Full cover must refuse the attack before consuming AP, ammunition or RNG.");
                }
                else if (kind == CoverKind.Corner)
                {
                    var attack = fight.Execute(proposal);
                    Assert(preview.Status == CombatActionStatus.Ready && preview.ToHit?.CoverPenalty == 40
                        && attack.Events.OfType<AttackResolved>().Single().Chance == preview.ToHit.Chance
                        && fighters[0].Weapon.Rounds == 11 && fighters[0].ActionPoints == preview.ActionPointsAfter,
                        "Corner preview must match the executed chance and resource cost with a clear CE line.");
                }
                else Assert(preview.Status == CombatActionStatus.Ready, "The compound gap must permit a shot with the CE line clear.");
            }
        });
        check("experimental compound combat refuses stale bindings and low cover sources", () =>
        {
            var world = World(Rock());
            var fighters = Fighters(Step(Hex, 0, 4), Step(Hex, 3));
            var closed = Bind(world, Shape("map3:door", 20300));
            Assert(world.Current.Doors.Toggle("map3:door", Step(20300, 2), 0, false) == DoorUseStatus.Ready, "Door did not open.");
            Reject(() => CombatSession.StartWithExperimentalCompoundCover(world, closed, fighters, new CombatTests.Scripted(), "player"));
            var low = Bind(world, Shape(height: CoverHeight.Low));
            Reject(() => CombatSession.StartWithExperimentalCompoundCover(world, low, fighters, new CombatTests.Scripted(), "player"));
        });
    }
}
