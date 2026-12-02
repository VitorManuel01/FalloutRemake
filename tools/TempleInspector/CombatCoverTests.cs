using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

internal static class CombatCoverTests
{
    const int TargetHex = 20100;
    sealed class Rolls : ICombatRandom
    {
        public int Calls { get; private set; }
        public int Percentile { get; set; } = 1;
        public int Between(int min, int max) { Calls++; return min == 1 && max == 100 ? Percentile : min; }
    }
    static void Assert(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    static void Reject(Action action)
    { try { action(); } catch (Exception error) when (error is ArgumentException or InvalidDataException) { return; } throw new InvalidDataException("Invalid cover input was accepted."); }
    static int Step(int hex, int direction, int count = 1)
    { for (int i = 0; i < count; i++) hex = FalloutGrid.Neighbor(hex, direction)!.Value; return hex; }
    static CoverSurface Surface(int hex, CoverHeight height = CoverHeight.Low, string key = "cover", int elevation = 0)
    {
        var point = FalloutGrid.HexCenter(hex);
        return new(key, hex, elevation, height, new(point.X, height == CoverHeight.Low ? .4 : 1, point.Z),
            new(.22, height == CoverHeight.Low ? .4 : 1, .22));
    }
    static MapObject Source(CoverSurface surface, int type = 2) => CombatTests.Blocker(surface.Hex, type, type << 24, surface.SourceKey);
    static CombatWeapon Pistol() => CombatWeapon.Primary("pistol", WeaponPrototypeData.Read(CombatTests.Pistol()), rounds: 12);
    static CombatantState Actor(string id, int hex, bool player, int team = 1, CombatWeapon? weapon = null, int resistance = 0)
    {
        var stats = DerivedCombatStats.ForCharacter(Special.Neutral);
        stats = stats with { MaxHitPoints = 500, CombatSkills = Enumerable.Repeat(80, 6).ToArray(),
            DamageResistance = Enumerable.Repeat(resistance, 7).ToArray() };
        return new(id, id, null, player ? 0 : team, player, hex, 0, stats, weapon ?? Pistol(), 500);
    }
    static CombatSession Fight(CoverSurface? surface, Rolls random, out CombatantState hero, out CombatantState target, bool enabled = true,
        MapObject? source = null, int? heroHex = null, CombatWeapon? weapon = null)
    {
        hero = Actor("player", heroHex ?? Step(TargetHex, 0, 5), true, weapon: weapon);
        target = Actor("target", TargetHex, false);
        var navigation = new HexNavigation(surface == null ? Array.Empty<MapObject>() : new[] { source ?? Source(surface) }, 0);
        return new(new[] { hero, target }, navigation, random, "player", cover: enabled && surface != null ? new(new[] { surface }) : null);
    }

    public static void Run(Action<string, Action> check)
    {
        check("Directional cover protects all six facing directions and never protects from behind or another elevation", () =>
        {
            for (int direction = 0; direction < 6; direction++)
            {
                var profile = new CombatCoverProfile(new[] { Surface(Step(TargetHex, direction)) });
                Assert(profile.Evaluate(Step(TargetHex, direction, 5), TargetHex, 0).Kind == CoverKind.Half, "Front half cover.");
                Assert(profile.Evaluate(Step(TargetHex, (direction + 3) % 6, 5), TargetHex, 0).Kind == CoverKind.None, "Behind is exposed.");
                Assert(profile.Evaluate(Step(TargetHex, direction, 5), TargetHex, 1).Kind == CoverKind.None, "Other elevation.");
            }
        });
        check("Cover is adjacent to the target not the shooter and never stacks its sources", () =>
        {
            int from = Step(TargetHex, 0, 5), near = Step(TargetHex, 0);
            var rows = new[] { Surface(near, key: "z"), Surface(near, key: "a") };
            var first = new CombatCoverProfile(rows).Evaluate(from, TargetHex, 0);
            var second = new CombatCoverProfile(rows.Reverse()).Evaluate(from, TargetHex, 0);
            Assert(first.Kind == CoverKind.Half && first.Sources.SequenceEqual(new[] { "a", "z" }) && first.Sources.SequenceEqual(second.Sources), "No stacking, deterministic provenance.");
            Assert(new CombatCoverProfile(new[] { Surface(Step(TargetHex, 0, 2)) }).Evaluate(from, TargetHex, 0).Kind == CoverKind.None, "Not adjacent.");
            Assert(new CombatCoverProfile(new[] { Surface(near) }).Evaluate(near, TargetHex, 0).Kind == CoverKind.None, "Shooter does not shelter its own target.");
        });
        check("Cover profiles reject ambiguous identities invalid bounds unknown heights and non-finite coordinates", () =>
        {
            var row = Surface(Step(TargetHex, 0));
            Reject(() => new CombatCoverProfile(new[] { row, row }));
            Reject(() => new CombatCoverProfile(new[] { row with { SourceKey = "" } }));
            Reject(() => new CombatCoverProfile(new[] { row with { Hex = -1 } }));
            Reject(() => new CombatCoverProfile(new[] { row with { Elevation = 3 } }));
            Reject(() => new CombatCoverProfile(new[] { row with { Height = (CoverHeight)99 } }));
            Reject(() => new CombatCoverProfile(new[] { row with { Center = row.Center with { X = double.NaN } } }));
            Reject(() => new CombatCoverProfile(new[] { row with { Center = row.Center with { X = double.MaxValue }, HalfSize = new(double.MaxValue, .4, .2) } }));
            Reject(() => new CombatCoverProfile(new[] { row with { HalfSize = new(-1, .4, .2) } }));
            Reject(() => new CombatCoverProfile(new[] { row with { HalfSize = new(.2, 2, .2) } }));
            Reject(() => new CombatCoverProfile(Enumerable.Repeat(row, CombatCoverProfile.MaxSurfaces + 1)));
            var mutable = new[] { row }; var profile = new CombatCoverProfile(mutable); mutable[0] = row with { Hex = 0 };
            Assert(profile.Evaluate(Step(TargetHex, 0, 5), TargetHex, 0).Kind == CoverKind.Half, "Profile snapshots its input.");
        });
        check("Classic combat remains unchanged by default and low cover never makes its hex walkable", () =>
        {
            var surface = Surface(Step(TargetHex, 0)); var random = new Rolls();
            var classic = Fight(surface, random, out var hero, out var target, enabled: false);
            var action = CombatActionProposal.Attack(hero.Id, target.Id);
            Assert(!classic.CoverEnabled && classic.Preview(action).Status == CombatActionStatus.AimBlocked, "Classic low solid blocks a shot.");
            var modern = Fight(surface, new Rolls(), out hero, out target);
            Assert(modern.CoverEnabled && modern.Preview(action).Status == CombatActionStatus.Ready
                && !modern.Movement.Passable(surface.Hex, hero), "Shot passes above authored low cover; movement stays blocked.");
            var open = Fight(null, new Rolls(), out hero, out target);
            Assert(open.Preview(action).ToHit == CombatResolver.ToHit(hero, target) && !open.CoverEnabled, "No-policy ToHit is identical.");
        });
        check("Half cover applies minus20 and plus10 effective AC without mutating armor or its damage calculation", () =>
        {
            var fight = Fight(Surface(Step(TargetHex, 0)), new Rolls(), out var hero, out var target);
            int ac = target.EffectiveArmorClass; var baseline = CombatResolver.ToHit(hero, target);
            var hit = fight.Preview(CombatActionProposal.Attack(hero.Id, target.Id)).ToHit!;
            Assert(hit.Cover == CoverKind.Half && hit.CoverPenalty == 20 && hit.CoverArmorClassBonus == 10
                && hit.TargetArmorClass == baseline.TargetArmorClass + 10 && hit.Raw == baseline.Raw - 30 && target.EffectiveArmorClass == ac,
                "Composed AC is per attack, applied exactly once.");
            Assert(fight.Preview(CombatActionProposal.Attack(hero.Id, target.Id)).Damage == DamageCalculator.Estimate(hero, target), "DT/DR unchanged.");
        });
        check("Covered preview and actual single shot use the same chance while preview consumes no random values", () =>
        {
            var random = new Rolls(); var fight = Fight(Surface(Step(TargetHex, 0)), random, out var hero, out var target);
            var action = CombatActionProposal.Attack(hero.Id, target.Id); var preview = fight.Preview(action);
            Assert(random.Calls == 0, "Read-only prediction.");
            var result = fight.Execute(action); var attack = result.Events.OfType<AttackResolved>().Single();
            Assert(result.Status == CombatActionStatus.Ready && attack.Chance == preview.ToHit!.Chance
                && result.Preview.ToHit == preview.ToHit && attack.Hit && hero.Weapon.Rounds == 11, "Resolution uses predicted chance and one round.");
        });
        check("Full cover refuses shots without AP ammunition damage or random changes and displays zero chance", () =>
        {
            var random = new Rolls(); var fight = Fight(Surface(Step(TargetHex, 0), CoverHeight.Tall), random, out var hero, out var target);
            int ap = hero.ActionPoints, rounds = hero.Weapon.Rounds, hp = target.HitPoints;
            var result = fight.Execute(CombatActionProposal.Attack(hero.Id, target.Id));
            Assert(result.Status == CombatActionStatus.AimBlocked && result.Preview.ToHit is { Chance: 0, CoverBlocksShot: true, Cover: CoverKind.Full }
                && result.Events.Length == 0 && hero.ActionPoints == ap && hero.Weapon.Rounds == rounds && target.HitPoints == hp && random.Calls == 0,
                "Full obstruction is not the minimum five-percent chance.");
        });
        check("Cover profile cannot invent a source or turn walls doors multihex objects or creatures into low cover", () =>
        {
            var surface = Surface(Step(TargetHex, 0));
            var unknown = Fight(surface with { SourceKey = "unknown" }, new Rolls(), out var hero, out var target, source: Source(surface));
            Assert(unknown.Preview(CombatActionProposal.Attack(hero.Id, target.Id)).Status == CombatActionStatus.AimBlocked
                && unknown.CoverAt(hero, target).Kind == CoverKind.None, "Unknown source cannot remove the actual blocker.");
            foreach (int type in new[] { 1, 3 }) Reject(() => Fight(surface, new Rolls(), out _, out _, source: Source(surface, type)));
            Reject(() => Fight(surface, new Rolls(), out _, out _, source: Source(surface) with { Subtype = 0 }));
            var multi = Source(surface); multi = multi with { Header = multi.Header with { Flags = HexNavigation.Multihex } };
            Reject(() => Fight(surface, new Rolls(), out _, out _, source: multi));
        });
        check("Open or hidden source geometry adds no cover while an explicitly closed door still blocks", () =>
        {
            var surface = Surface(Step(TargetHex, 0), CoverHeight.Tall); var source = Source(surface) with { Subtype = 0 };
            var closed = Fight(surface, new Rolls(), out var hero, out var target, source: source);
            Assert(closed.CoverAt(hero, target).Kind == CoverKind.Full, "Closed door.");
            foreach (int flags in new[] { HexNavigation.NoBlock | HexNavigation.ShootThru, HexNavigation.Hidden })
            {
                var fight = Fight(surface, new Rolls(), out hero, out target, source: source with { Header = source.Header with { Flags = flags } });
                Assert(fight.CoverAt(hero, target).Kind == CoverKind.None && fight.Preview(CombatActionProposal.Attack(hero.Id, target.Id)).Status == CombatActionStatus.Ready,
                    "Inactive authored surface cannot create phantom cover.");
            }
        });
        check("Melee keeps the original line blockers and thrown attacks use the optional directional protection", () =>
        {
            var surface = Surface(Step(TargetHex, 0)); var spear = WeaponPrototypeData.Read(CombatTests.Spear());
            var fight = Fight(surface, new Rolls(), out var hero, out var target, heroHex: Step(TargetHex, 0, 2), weapon: CombatWeapon.Primary("spear", spear));
            Assert(fight.Preview(CombatActionProposal.Attack(hero.Id, target.Id)) is { Status: CombatActionStatus.AimBlocked, ToHit.Cover: CoverKind.None }, "Reach-two melee cannot stab through a crate.");
            fight = Fight(surface, new Rolls(), out hero, out target, weapon: CombatWeapon.Secondary("spear", spear));
            Assert(fight.Preview(CombatActionProposal.Attack(hero.Id, target.Id)) is { Status: CombatActionStatus.Ready, ToHit.Cover: CoverKind.Half }, "Thrown projectile.");
        });
        check("AI hit evaluation uses the simulated attack position and keeps the CE no-distance calculation", () =>
        {
            var fight = Fight(Surface(Step(TargetHex, 0)), new Rolls(), out var hero, out var target);
            int exposed = Step(TargetHex, 3, 5), original = hero.Hex;
            Assert(fight.DetermineToHit(hero, target).Cover == CoverKind.Half && fight.DetermineToHit(hero, target, fromHex: exposed).Cover == CoverKind.None
                && fight.AiHitChance(hero, target, fromHex: exposed, useDistance: false) == Math.Min(95, CombatResolver.ToHit(hero, target, fromHex: exposed, useDistance: false).Raw)
                && hero.Hex == original, "Virtual attacks do not reuse current-position cover or move the actor.");
        });
        check("Corner protection applies minus40 only beside a genuinely free CE shot line", () =>
        {
            for (int direction = 0; direction < 6; direction++)
            {
                int from = Step(TargetHex, direction, 5);
                var fromPoint = FalloutGrid.HexCenter(from); var targetPoint = FalloutGrid.HexCenter(TargetHex);
                double dx = fromPoint.X - targetPoint.X, dz = fromPoint.Z - targetPoint.Z, length = Math.Sqrt(dx * dx + dz * dz);
                int sourceHex = Enumerable.Range(0, 6).Select(d => Step(TargetHex, d)).First(h =>
                {
                    var anchor = FalloutGrid.HexCenter(h);
                    return h != Step(TargetHex, direction) && (anchor.X - targetPoint.X) * dx + (anchor.Z - targetPoint.Z) * dz > 0
                        && OriginalStraightPath.FirstBlocked(from, TargetHex, t => t == h, nodeStep: 32) == null;
                });
                var anchorPoint = FalloutGrid.HexCenter(sourceHex);
                double side = Math.Sign((anchorPoint.X - targetPoint.X) * -dz + (anchorPoint.Z - targetPoint.Z) * dx);
                var surface = Surface(sourceHex, CoverHeight.Tall) with {
                    Center = new(targetPoint.X + .6 * dx / length - side * .25 * dz / length, 1,
                        targetPoint.Z + .6 * dz / length + side * .25 * dx / length), HalfSize = new(.06, 1, .06) };
                var fight = Fight(surface, new Rolls(), out var hero, out var target, heroHex: from);
                var preview = fight.Preview(CombatActionProposal.Attack(hero.Id, target.Id));
                var baseline = CombatResolver.ToHit(hero, target);
                Assert(preview.Status == CombatActionStatus.Ready && preview.ToHit is { Cover: CoverKind.Corner, CoverPenalty: 40, CoverArmorClassBonus: 0 }
                    && preview.ToHit.Raw == baseline.Raw - 40 && !fight.LineOfFire.Blocked(hero, target, out _), "Free center with one protected body edge.");
            }
        });
        check("Cover modifiers precede the chance clamp and ammunition modifies effective AC only once", () =>
        {
            var hero = Actor("player", Step(TargetHex, 0, 5), true); var target = Actor("target", TargetHex, false);
            var highSkill = hero.Stats with { CombatSkills = Enumerable.Repeat(120, 6).ToArray() };
            hero = new(hero.Id, hero.Name, null, 0, true, hero.Hex, 0, highSkill, Pistol(), 500);
            var baseline = CombatResolver.ToHit(hero, target);
            var hit = CombatResolver.ToHit(hero, target, cover: CoverKind.Half);
            Assert(baseline.Raw > 95 && hit.Raw == baseline.Raw - 30 && hit.Chance == Math.Clamp(baseline.Raw - 30, 5, 95)
                && hit.Chance != baseline.Chance - 30, "Apply cover to raw odds, not the already clamped percentage.");
            var ammo = AmmoPrototypeData.Read(CombatTests.Item(29, 4, 81, 0,
                put => { put(57, 8); put(61, 24); put(65, -25); put(73, 1); put(77, 1); }));
            hero = Actor("player", Step(TargetHex, 0, 5), true, weapon: Pistol() with { Ammo = ammo });
            baseline = CombatResolver.ToHit(hero, target); hit = CombatResolver.ToHit(hero, target, cover: CoverKind.Half);
            Assert(baseline.TargetArmorClass == 0 && hit.TargetArmorClass == 0 && hit.Raw == baseline.Raw - 20 && hit.CoverArmorClassBonus == 10,
                "AC bonus is nominal before the ammo adjustment and the nonnegative AC clamp; no double counting.");
        });
        check("Cover affects secondary burst victims and the AI friendly-fire simulation with the same odds", () =>
        {
            const int shooterHex = 20100; int mainHex = shooterHex + 1000;
            int rotation = OriginalStraightPath.RotationTo(mainHex, shooterHex);
            int leftEnd = OriginalStraightPath.TileBeyond(shooterHex, Step(mainHex, (rotation + 1) % 6), 20);
            int friendHex = -1;
            OriginalStraightPath.FirstBlocked(shooterHex, leftEnd, t => { if (FalloutGrid.Distance(shooterHex, t) != 3) return false; friendHex = t; return true; }, nodeStep: 32);
            int lowHex = Enumerable.Range(0, 6).Select(d => Step(friendHex, d)).First(h =>
                FalloutGrid.Distance(shooterHex, h) == 2 && OriginalStraightPath.FirstBlocked(shooterHex, friendHex, t => t == h, nodeStep: 32) == h);
            var surface = Surface(lowHex) with { HalfSize = new(.48, .4, .48) };
            var burst = Pistol() with { Name = "synthetic burst fixture", BurstRounds = 10, AmmoCapacity = 30, Rounds = 30, ActionPoints = 6, Range = 20 };
            (CombatSession Fight, CombatantState Hero, CombatantState Target, CombatantState Friend, Rolls Random) Fixture(bool cover)
            {
                var random = new Rolls(); var hero = Actor("player", shooterHex, true, weapon: burst);
                var target = Actor("target", mainHex, false); var friend = Actor("friend", friendHex, false, team: 0, resistance: 20);
                var nav = new HexNavigation(cover ? new[] { Source(surface) } : Array.Empty<MapObject>(), 0);
                var fight = new CombatSession(new[] { hero, target, friend }, nav, random, "player", cover: cover ? new(new[] { surface }) : null);
                return (fight, hero, target, friend, random);
            }
            var baseline = Fixture(false); var modern = Fixture(true);
            var open = baseline.Fight.DetermineToHit(baseline.Hero, baseline.Friend);
            var protectedHit = modern.Fight.DetermineToHit(modern.Hero, modern.Friend);
            Assert(protectedHit.Cover == CoverKind.Half && protectedHit.Chance < open.Chance
                && modern.Fight.CoverAt(modern.Hero, modern.Target).Kind == CoverKind.None,
                $"Only the side victim is protected: friend={friendHex}, low={lowHex}, cover={protectedHit.Cover}, odds={open.Chance}/{protectedHit.Chance}, main={modern.Fight.CoverAt(modern.Hero, modern.Target).Kind}.");
            int roll = (open.Chance + protectedHit.Chance) / 2;
            baseline.Random.Percentile = roll; modern.Random.Percentile = roll;
            Assert(baseline.Fight.WeaponEndangersFriends(baseline.Hero, baseline.Target)
                && !modern.Fight.WeaponEndangersFriends(modern.Hero, modern.Target), "AI simulation uses the victim's actual cover.");
            Assert(baseline.Hero.Weapon.Rounds == 30 && modern.Hero.Weapon.Rounds == 30 && modern.Friend.HitPoints == 500, "Simulation does not spend real ammunition or HP.");
            var exposed = baseline.Fight.Execute(CombatActionProposal.Attack("player", "target")).Events.OfType<BurstFired>().Single();
            var sheltered = modern.Fight.Execute(CombatActionProposal.Attack("player", "target")).Events.OfType<BurstFired>().Single();
            Assert(exposed.Others.Any(o => o.TargetId == "friend") && sheltered.Others.All(o => o.TargetId != "friend")
                && exposed.RoundsFired == sheltered.RoundsFired && modern.Friend.HitPoints == 500, "Real secondary shots use the same protected chance.");
        });
        check("A full geometric obstruction stops a burst line before it reaches an exposed victim behind the protected one", () =>
        {
            const int from = 20100; int targetHex = from + 600;
            int rotation = OriginalStraightPath.RotationTo(targetHex, from);
            int leftEnd = OriginalStraightPath.TileBeyond(from, Step(targetHex, (rotation + 1) % 6), 20);
            int rightEnd = OriginalStraightPath.TileBeyond(from, Step(targetHex, (rotation + 5) % 6), 20);
            int frontHex = from + 1200, behindHex = from + 1600;
            var origin = FalloutGrid.HexCenter(from); var frontPoint = FalloutGrid.HexCenter(frontHex);
            double dx = origin.X - frontPoint.X, dz = origin.Z - frontPoint.Z, length = Math.Sqrt(dx * dx + dz * dz);
            bool On(int end, int tile) => OriginalStraightPath.FirstBlocked(from, end, t => t == tile, nodeStep: 32) == tile;
            int sourceHex = Enumerable.Range(0, 6).Select(d => Step(frontHex, d)).First(h => {
                var anchor = FalloutGrid.HexCenter(h);
                return FalloutGrid.Distance(h, behindHex) > 1 && (anchor.X - frontPoint.X) * dx + (anchor.Z - frontPoint.Z) * dz > 0
                    && !On(leftEnd, h) && !On(rightEnd, h) && !On(behindHex, h);
            });
            var surface = Surface(sourceHex, CoverHeight.Tall) with {
                Center = new(frontPoint.X + .45 * dx / length, 1, frontPoint.Z + .45 * dz / length), HalfSize = new(.1, 1, .1) };
            (CombatSession Fight, CombatantState Hero) Fixture(bool enabled)
            {
                var hero = Actor("player", from, true, weapon: Pistol() with { BurstRounds = 10, Rounds = 30, AmmoCapacity = 30, ActionPoints = 6, Range = 20 });
                var target = Actor("target", targetHex, false);
                target = new(target.Id, target.Name, null, 1, false, targetHex, 0, target.Stats with { ArmorClass = 200 }, Pistol(), 500);
                var front = Actor("front", frontHex, false);
                front = new(front.Id, front.Name, null, 1, false, frontHex, 0, front.Stats with { ArmorClass = 200 }, Pistol(), 500);
                var behind = Actor("behind", behindHex, false);
                return (new(new[] { hero, target, front, behind }, new HexNavigation(new[] { Source(surface) }, 0), new Rolls { Percentile = 20 },
                    "player", cover: enabled ? new(new[] { surface }) : null), hero);
            }
            var baseline = Fixture(false); var modern = Fixture(true);
            var previewBehind = modern.Fight.Combatants.Single(c => c.Id == "behind");
            Assert(modern.Fight.CoverAt(modern.Hero, previewBehind).Kind == CoverKind.None, "The rear victim alone is not adjacent to cover.");
            var open = baseline.Fight.Execute(CombatActionProposal.Attack("player", "target")).Events.OfType<BurstFired>().Single();
            var blocked = modern.Fight.Execute(CombatActionProposal.Attack("player", "target")).Events.OfType<BurstFired>().Single();
            Assert(open.Others.Any(o => o.TargetId == "behind") && blocked.Others.All(o => o.TargetId != "behind"), "Geometry blocks further travel, not only the first victim's probability.");
        });
        check("A missed thrown weapon stops at authored full cover instead of striking or landing behind its protected bystander", () =>
        {
            int from = Step(TargetHex, 0, 6), primaryHex = Step(TargetHex, 0, 3);
            var start = FalloutGrid.HexCenter(from); var end = FalloutGrid.HexCenter(TargetHex);
            double dx = start.X - end.X, dz = start.Z - end.Z, length = Math.Sqrt(dx * dx + dz * dz);
            int barrierHex = Enumerable.Range(0, 6).Select(d => Step(TargetHex, d)).First(h => {
                var p = FalloutGrid.HexCenter(h);
                return (p.X - end.X) * dx + (p.Z - end.Z) * dz > 0
                    && OriginalStraightPath.FirstBlocked(from, TargetHex, t => t == h, nodeStep: 32) == null;
            });
            var surface = Surface(barrierHex, CoverHeight.Tall) with {
                Center = new(end.X + .45 * dx / length, 1, end.Z + .45 * dz / length), HalfSize = new(.1, 1, .1) };
            var hero = Actor("player", from, true, weapon: CombatWeapon.Secondary("spear", WeaponPrototypeData.Read(CombatTests.Spear())));
            var target = Actor("target", primaryHex, false); var bystander = Actor("bystander", TargetHex, false);
            var fight = new CombatSession(new[] { hero, target, bystander }, new HexNavigation(new[] { Source(surface) }, 0),
                new Rolls { Percentile = 100 }, "player", cover: new(new[] { surface }));
            var result = fight.Execute(CombatActionProposal.Attack("player", "target"));
            Assert(result.Status == CombatActionStatus.Ready && result.Events.OfType<AttackResolved>().Single().Hit == false
                && !result.Events.OfType<StrayHit>().Any() && bystander.HitPoints == 500
                && result.Events.OfType<WeaponThrown>().Single().LandingHex == barrierHex, "An obstruction also owns the thrown item's landing.");
        });
    }
}
