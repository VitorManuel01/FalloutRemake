using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>PRL-01 travel across the five prologue maps and PRL-02 village quests (well, Jordan) on synthetic sources.</summary>
internal static class PrologueTests
{
    // The audited exit graph (ArroyoPrologueScriptAudit on the vanilla data): every exit hex, its destination and the arrival.
    private static readonly (int Map, int Hex, int To, int Arrival)[] Exits =
    {
        (3, 20110, 126, 20210), (126, 20112, 3, 20212), (126, 20114, 4, 20214), (4, 20116, 126, 20216),
        (4, 20118, 35, 20218), (35, 20120, 4, 20220), (4, 20122, 5, 20222), (5, 20124, 4, 20224), (5, 20126, TempleTravel.WorldMapDestination, -1),
    };
    private const int WellHex = 20500, WellSid = 0x04000011, JordanHex = 20700, JordanSid = 0x04000012;

    private static MapDocument Map(int id)
    {
        var template = WorldTests.Map(id, 0).ObjectLayers[0].Objects[0];
        var objects = Exits.Where(e => e.Map == id).Select((e, i) => template with
        {
            Key = $"map{id}:exit{e.Hex}", Offset = 10 + i, Header = template.Header with { Id = 10 + i, Tile = e.Hex },
            State = new Dictionary<string, int> { ["destinationMap"] = e.To, ["destinationElevation"] = 0, ["destinationTile"] = e.Arrival, ["destinationRotation"] = 0 },
        }).ToList();
        var map = WorldTests.Map(id, 0);
        var bindings = new List<ScriptBinding>();
        if (id == 4)
        {
            var scenery = template with { Key = "map4:well", Offset = 90, Subtype = null,
                Header = template.Header with { Id = 90, Tile = WellHex, Pid = 0x0200037F, Fid = 0x02000001, Flags = 0, Sid = WellSid },
                State = new Dictionary<string, int>() };
            var jordan = scenery with { Key = "map4:jordan", Offset = 91, Header = scenery.Header with { Id = 91, Tile = JordanHex, Pid = 0x01000003, Fid = 0x01000001, Sid = JordanSid } };
            objects.Add(scenery); objects.Add(jordan);
            bindings.Add(new ScriptBinding(WellSid, 400, new ResourceIdentity(ArroyoQuestProfile.WellProgram, "synthetic", 2682, ArroyoQuestProfile.WellHash)));
            bindings.Add(new ScriptBinding(JordanSid, 401, new ResourceIdentity(ArroyoQuestProfile.JordanProgram, "synthetic", 9684, ArroyoQuestProfile.JordanHash)));
            map = map with { Source = map.Source with { Path = "maps/arvillag.map", Size = 216200, Sha256 = ArroyoRewardProfile.MapHash } };
        }
        return map with { ObjectLayers = new[] { new ObjectLayer(0, 0, objects.Count, objects.ToArray()) }, ScriptBindings = bindings.ToArray() };
    }
    private static readonly Dictionary<int, MapDocument> Maps = ArroyoPrologue.Maps.ToDictionary(id => id, Map);
    private static WorldSession World(int initial = 3, Func<MapDocument, ArroyoQuestProfile>? quests = null)
        => new(id => Maps[id], ArroyoPrologue.Maps, initial, questProfile: quests);
    private static WorldSession Reload(WorldSession world, int initial = 3, Func<MapDocument, ArroyoQuestProfile>? quests = null)
        => WorldSession.Restore(id => Maps[id], ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", initial, questProfile: quests);
    private static ExitOption Walk(WorldSession world, int to)
    {
        var exit = Exits.Single(e => e.Map == world.CurrentMap && e.To == to);
        world.Current.Travel.Arrive(new(world.CurrentMap, 0, exit.Hex, 0));
        return world.UseExit(false);
    }
    private static ArroyoQuestProfile Profile(MapDocument _) => ArroyoQuestProfile.Synthetic();

    public static void Run(Action<string, Action> check)
    {
        check("PRL-05 march duration and fog match across frame batches and a mid-route checkpoint", () =>
        {
            WorldSession AtBridge()
            {
                var world = World(5);
                world.Current.Travel.Arrive(new(5, 0, 20126, 0));
                Assert(world.OpenWorldMap(false) && world.SetWorldMapTarget(PrologueWorldMap.Klamath));
                return world;
            }

            var batch = AtBridge();
            batch.MarchWorldMap(100);
            var small = AtBridge();
            for (int i = 0; i < 4; i++) small.MarchWorldMap(10);
            small = Reload(small, 5);
            Assert(small.OnWorldMap && small.WorldMapTarget == PrologueWorldMap.Klamath);
            for (int i = 0; i < 6; i++) small.MarchWorldMap(10);
            Assert(small.WorldMapPosition == batch.WorldMapPosition && small.GameTime == batch.GameTime
                && small.WorldMapExplored.SequenceEqual(batch.WorldMapExplored));
        });

        check("PRL-05 checkpoint refuses an untravelled teleport or missing visibility around the party", () =>
        {
            var world = World(5);
            world.Current.Travel.Arrive(new(5, 0, 20126, 0));
            Assert(world.OpenWorldMap(false));
            var saved = world.Capture("catalog");
            var route = saved.WorldMap!;
            foreach (var invalid in new[] { route with { Position = PrologueWorldMap.Klamath }, route with { Explored = new[] { 0 } } })
            {
                try { WorldSession.Restore(id => Maps[id], ArroyoPrologue.Maps, saved with { WorldMap = invalid }, "catalog", 5); }
                catch (InvalidDataException) { continue; }
                throw new InvalidDataException("World map checkpoint accepted invalid state.");
            }
        });
        check("PRL-05 lethal poison stops an overland march before moving or charging the failed step", () =>
        {
            var world = World(5);
            world.Current.Travel.Arrive(new(5, 0, 20126, 0));
            var saved = world.Capture("catalog");
            world = WorldSession.Restore(id => Maps[id], ArroyoPrologue.Maps, saved with
            {
                Combat = saved.Combat! with { PlayerHitPoints = 1, Poison = new SavedPoison(1, 1) }
            }, "catalog", 5);
            long time = world.GameTime;
            Assert(world.OpenWorldMap(false) && world.SetWorldMapTarget(PrologueWorldMap.Klamath));
            var outcome = world.MarchWorldMap(10);
            Assert(outcome.Died && outcome.Ticks == 0 && world.GameTime == time
                && world.WorldMapPosition == PrologueWorldMap.Arroyo && world.WorldMapTarget == null);
        });
        check("PRL-05 resolves a healing interval before poison due later in the same travel step", () =>
        {
            const int traveled = 3 * PrologueWorldMap.TicksPerHour - 1;
            var world = World(5);
            world.Current.Travel.Arrive(new(5, 0, 20126, 0));
            world.AdvanceTime(traveled);
            Assert(world.OpenWorldMap(false) && world.SetWorldMapTarget(PrologueWorldMap.Klamath));
            var saved = world.Capture("catalog");
            world = WorldSession.Restore(id => Maps[id], ArroyoPrologue.Maps, saved with
            {
                Combat = saved.Combat! with { PlayerHitPoints = 1, Poison = new SavedPoison(1, 2) },
                WorldMap = saved.WorldMap! with { TravelTicks = traveled }
            }, "catalog", 5);
            long before = world.GameTime;
            var outcome = world.MarchWorldMap(1);
            Assert(!outcome.Died && outcome.Ticks > 2 && world.HitPoints > 0 && world.Poison.Level == 0
                && world.GameTime == before + outcome.Ticks && world.WorldMapTravelTicks == traveled + outcome.Ticks);
        });
        check("PRL-01 prologue travels every audited exit both ways across the five maps and arrives where the exit grid points", () =>
        {
            var world = World();
            int[] route = { 126, 4, 35, 4, 5, 4, 126, 3 };
            foreach (int to in route)
            {
                int from = world.CurrentMap;
                ExitOption option = Walk(world, to);
                var exit = Exits.Single(e => e.Map == from && e.To == to);
                Assert(option.Status == ExitStatus.Ready && world.CurrentMap == to && world.Location == new ActorLocation(to, 0, exit.Arrival, 0));
            }
            Assert(world.EnteredMaps.SequenceEqual(new[] { 3, 4, 5, 35, 126 }) && world.Areas.Count == 5 && world.Experience == 0);
        });
        check("PRL-01 arbridge's world-map exit is reported, never travelled, and an unlisted map stays unavailable", () =>
        {
            var world = World(5);
            world.Current.Travel.Arrive(new(5, 0, 20126, 0));
            Assert(world.PreviewExitAt(0, 20126).Status == ExitStatus.WorldMap && world.InspectExit(false).Status == ExitStatus.WorldMap);
            Assert(world.UseExit(false).Status == ExitStatus.WorldMap && world.CurrentMap == 5 && world.Location.Hex == 20126 && world.Areas.Count == 1);
            var narrow = new WorldSession(id => Maps[id], new[] { 3, 4, 126 }, 4);
            narrow.Current.Travel.Arrive(new(4, 0, 20118, 0));
            Assert(narrow.UseExit(false).Status == ExitStatus.UnavailableMap && narrow.CurrentMap == 4 && narrow.Areas.Count == 1);
        });
        check("PRL-01 a save made after visiting all five maps restores every area, position and entry, and the trip continues", () =>
        {
            var world = World();
            foreach (int to in new[] { 126, 4, 35, 4, 5 }) Walk(world, to);
            var restored = Reload(world);
            Assert(restored.CurrentMap == 5 && restored.Location == world.Location && restored.EnteredMaps.SequenceEqual(world.EnteredMaps)
                && restored.Areas.Select(a => a.Travel.Location).SequenceEqual(world.Areas.Select(a => a.Travel.Location)));
            Assert(Walk(restored, 4).Status == ExitStatus.Ready && Walk(restored, 35).Status == ExitStatus.Ready && restored.CurrentMap == 35);
            Assert(CheckpointFile.Encode(Reload(restored).Capture("catalog")).SequenceEqual(CheckpointFile.Encode(restored.Capture("catalog"))));
            Rejects(() => WorldSession.Restore(id => Maps[id], new[] { 3, 4, 126 }, world.Capture("catalog"), "catalog"));
        });
        check("PRL-02 the well takes Repair once next to it: 100 XP, no roll, kept by a save and never granted twice", () =>
        {
            var world = World(4, Profile);
            int well = WellHex, near = FalloutGrid.Neighbor(well, 0)!.Value;
            Assert(world.SupportsSkillOn(CharacterSkill.Repair, "map4:well") && !world.SupportsSkillOn(CharacterSkill.Science, "map4:well"));
            world.Current.Travel.Arrive(new(4, 0, 20300 - 2, 0));
            Assert(world.UseSkillOn(CharacterSkill.Repair, "map4:well", false).Status == PrologueSkillUseStatus.TooFar && world.Experience == 0);
            world.Current.Travel.Arrive(new(4, 0, near, 0));
            Assert(world.UseSkillOn(CharacterSkill.Repair, "map4:well", true).Status == PrologueSkillUseStatus.Busy);
            Assert(world.UseSkillOn(CharacterSkill.Science, "map4:well", false).Status == PrologueSkillUseStatus.NotSupported);
            Assert(world.UseSkillOn(CharacterSkill.Repair, "missing", false).Status == PrologueSkillUseStatus.NoTarget);
            var done = world.UseSkillOn(CharacterSkill.Repair, "map4:well", false);
            Assert(done is { Status: PrologueSkillUseStatus.Ready, Experience: 100, MessageId: ArroyoQuestProfile.WellRepairedMessage } && world.Experience == 100 && world.WellRepaired);
            Assert(world.UseSkillOn(CharacterSkill.Repair, "map4:well", false).Status == PrologueSkillUseStatus.AlreadyDone && world.Experience == 100);
            var restored = Reload(world, 4, Profile);
            Assert(restored.WellRepaired && restored.Experience == 100
                && restored.UseSkillOn(CharacterSkill.Repair, "map4:well", false).Status == PrologueSkillUseStatus.AlreadyDone && restored.Experience == 100);
            Rejects(() => Reload(world, 4));
            restored.Reset();
            Assert(!restored.WellRepaired && restored.Experience == 0 && restored.ArroyoQuests == null);
        });
        check("PRL-02 without the verified village scripts the well and Jordan stay unavailable", () =>
        {
            var world = World(4);
            world.Current.Travel.Arrive(new(4, 0, FalloutGrid.Neighbor(WellHex, 0)!.Value, 0));
            Assert(world.UseSkillOn(CharacterSkill.Repair, "map4:well", false).Status == PrologueSkillUseStatus.UnverifiedSource && world.Experience == 0);
            Assert(world.CanTrainWithJordan(false) == JordanTrainingStatus.UnverifiedSource && world.TrainWithJordan(false) == JordanTrainingStatus.UnverifiedSource);
            Assert(World(3, Profile).CanTrainWithJordan(false) == JordanTrainingStatus.NoJordan);
        });
        check("PRL-02 Jordan trains once: 8 game hours pass and Melee rises by 10, kept by a save; refused below his guard", () =>
        {
            var world = World(4, Profile);
            int melee = world.Sheet.Skill(CharacterSkill.MeleeWeapons); long time = world.GameTime;
            Assert(melee >= ArroyoQuestProfile.JordanMinimumMelee && world.Sheet.Effective.Intelligence >= 4);
            Assert(world.TrainWithJordan(true) == JordanTrainingStatus.Busy && !world.JordanTrained);
            Assert(world.TrainWithJordan(false) == JordanTrainingStatus.Ready && world.JordanTrained
                && world.Sheet.Skill(CharacterSkill.MeleeWeapons) == melee + 10 && world.GameTime == time + ArroyoQuestProfile.JordanTicks);
            Assert(world.TrainWithJordan(false) == JordanTrainingStatus.AlreadyTrained && world.Sheet.Skill(CharacterSkill.MeleeWeapons) == melee + 10);
            var restored = Reload(world, 4, Profile);
            Assert(restored.JordanTrained && restored.Sheet.Skill(CharacterSkill.MeleeWeapons) == melee + 10 && restored.GameTime == world.GameTime);
            // A spending session keeps the trained points on its sheet.
            Assert(restored.BeginSkillSpending().Sheet.Skill(CharacterSkill.MeleeWeapons) == melee + 10);
            var weak = World(4, Profile);
            weak.StartNewGame(PlayerCharacter.Create("Fraco", new Special(2, 9, 9, 9, 4, 2, 5), Array.Empty<CharacterTrait>(), new[] { 0, 1, 2 }, 25, 0));
            Assert(weak.Sheet.Skill(CharacterSkill.MeleeWeapons) < 36 && weak.TrainWithJordan(false) == JordanTrainingStatus.Refused && !weak.JordanTrained);
            var tagged = World(4, Profile);
            tagged.StartNewGame(PlayerCharacter.Create("Lanceiro", new Special(5, 5, 5, 5, 5, 10, 5), Array.Empty<CharacterTrait>(), new[] { CharacterSkill.MeleeWeapons, 0, 1 }, 25, 0));
            int taggedMelee = tagged.Sheet.Skill(CharacterSkill.MeleeWeapons);
            Assert(tagged.TrainWithJordan(false) == JordanTrainingStatus.Ready && tagged.Sheet.Skill(CharacterSkill.MeleeWeapons) == taggedMelee + 10);
        });
        check("PRL-02 script skill points count like spent points and double on a tagged skill (critter_mod_skill halves them)", () =>
        {
            var neutral = PlayerCharacter.Neutral;
            var points = new int[CharacterSkill.Count]; points[CharacterSkill.MeleeWeapons] = 10;
            var trained = neutral.WithScriptSkillPoints(points);
            Assert(trained.Skill(CharacterSkill.MeleeWeapons) == neutral.Skill(CharacterSkill.MeleeWeapons) + 10 && ReferenceEquals(trained.Creation, neutral.Creation));
            Assert(trained.WithSkillRaises(new int[CharacterSkill.Count]).Skill(CharacterSkill.MeleeWeapons) == trained.Skill(CharacterSkill.MeleeWeapons));
            Rejects(() => neutral.WithScriptSkillPoints(new int[3]), typeof(ArgumentException));
        });
    }
    private static void Rejects(Action action, Type? error = null)
    {
        try { action(); }
        catch (Exception e) when (error == null ? e is InvalidDataException : error.IsInstanceOfType(e)) { return; }
        throw new Exception("Prologue fixture accepted an invalid state.");
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Prologue assertion failed."); }
}
