using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using FalloutRemake.TempleInspector;

/// <summary>
/// KLA-001 travel on the installed data, starting in Klamath Downtown: every exit grid of Downtown and back, the Mall manhole
/// and ladder into the Rat Caves and every Rat Caves ladder (same map for map 0), the Grazing Area by load_map (kcdunton/kctorr
/// Node975/Node020), the world map from Downtown (map -2 and map 0 exit grids) and the town entrances that open after a visit.
/// The RPU routes include both outcomes for Keeng Ra'at, as well as Ardin's discovery route and Smiley's rescue.
/// Each leg is saved and restored. Maps the catalog refuses (Vanilla klaratcv/klagraz, header index -1) are reported unavailable.
/// </summary>
public static class KlamathTravelReport
{
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var unavailable = PrologueWorldMap.KlamathMaps.Where(id => { try { Load(id); return false; } catch (InvalidDataException) { return true; } }).ToArray();
        var profile = ScriptDialogueProfile.Create(data);
        // Template doors (TemplateDoorProfile) of every campaign map: script, locked after map_enter, trap armed.
        var templateDoors = PrologueWorldMap.CampaignMaps.Where(id => !unavailable.Contains(id)).Select(id => new
        {
            MapId = id,
            Doors = profile.TemplateDoors(Load(id)).GroupBy(p => (p.Value.Script.Program, p.Value.Locked, p.Value.TrapArmed))
                .Select(g => new { g.Key.Program, g.Key.Locked, g.Key.TrapArmed, Count = g.Count() }).OrderBy(g => g.Program).ToArray(),
            ScriptedDoors = Load(id).ObjectLayers.SelectMany(l => l.Objects).Count(o => o.Header.Pid >> 24 == 2 && o.Subtype == 0 && o.Header.Sid != -1),
        }).ToArray();
        bool rpu = data.ResolvedProfile == DataProfile.RestorationProject;
        var aiPackets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        var world = new WorldSession(Load, PrologueWorldMap.CampaignMaps, rpu ? 3 : PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets,
            scriptProfile: () => profile);
        if (rpu)
        {
            // Stage the route at Downtown with the original Temple starter kit so the fight uses an owned weapon.
            world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(10, 5, 5, 4, 4, 10, 2), new[] { CharacterTrait.HeavyHanded },
                new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Lockpick, CharacterSkill.Speech }, 25, 0));
            if (world.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready)
                throw new InvalidOperationException("Could not stage the RPU trip at the Downtown entrance.");
            world.SetActiveHand(Hand.Right);
            var spear = world.Carried.Single(i => i.Source.Header.Pid == WorldSession.StartingSpearPid);
            if (world.Wield(spear, Hand.Right, false) != HandStatus.Ready)
                throw new InvalidOperationException("Could not wield the Temple spear for the Rat Caves trip.");
        }
        var legs = new List<object>();
        int saves = 0, ladderRotation = -1;

        WorldSession Saved(string leg)
        {
            var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
            var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, world.InitialMap,
                runtimePrototype: prototypes.Get, aiPackets: aiPackets,
                scriptProfile: () => profile);
            if (loaded.CurrentMap != world.CurrentMap || loaded.Location != world.Location || !loaded.EnteredMaps.SequenceEqual(world.EnteredMaps)
                || loaded.OnWorldMap != world.OnWorldMap || loaded.WorldMapPosition != world.WorldMapPosition
                || loaded.WorldMapTarget != world.WorldMapTarget || loaded.WorldMapTravelTicks != world.WorldMapTravelTicks
                || loaded.Experience != world.Experience || loaded.GameTime != world.GameTime
                || !loaded.KnownAreas.Order().SequenceEqual(world.KnownAreas.Order()))
                throw new InvalidOperationException($"Save/load changed the Klamath trip after {leg}.");
            saves++;
            return loaded;
        }
        void Leg(string name, ExitOption option, ActorLocation? expected)
        {
            if (expected is { Rotation: -1 }) expected = expected with { Rotation = ladderRotation };
            bool unavailableMap = option.Destination is { } d && unavailable.Contains(d.Map) || option.Status == ExitStatus.UnavailableMap;
            if (expected == null ? option.Status != ExitStatus.UnavailableMap : option.Status != ExitStatus.Ready || world.Location != expected)
                throw new InvalidOperationException($"{name}: {option.Status} at {world.Location}, expected {expected?.ToString() ?? "unavailable"}.");
            legs.Add(new { Leg = name, Status = option.Status.ToString(), Arrival = expected == null ? null : world.Location, Unavailable = unavailableMap });
            if (expected != null) Saved(name);
        }
        MapObject[] Exits(int to) => world.Current.Map.AllObjects.Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017
            && o.Header.Elevation == world.Location.Elevation && o.State.GetValueOrDefault("destinationMap", int.MinValue) == to).ToArray();
        var onFoot = new List<object>();
        int pickedXp = 0;
        // Walks the dude to one of these hexes as a player would: along the current doors, opening each closed door on the way and
        // picking the template locks (Lockpick roll forced to success here; the roll itself is the skill system's). Only when no
        // route exists even then is the dude placed next to the target ("Placed"), and the report says so.
        void Reach(string leg, int[] targets, bool allowPlacement = true)
        {
            if (targets.Length == 0) throw new InvalidOperationException($"{leg}: no destination hexes.");
            int from = world.Location.Hex, elevation = world.Location.Elevation;
            var opened = new List<string>();
            HexNavigation Openable() => new(world.Current.Map.AllObjects.Select(o => world.EffectiveObject(world.CurrentMap, o))
                .Concat(world.RatCaveRubble(world.CurrentMap)), elevation, o => world.Current.Doors.Get(o.Key) is DoorState door
                ? (!door.IsLocked || world.Current.Doors.TemplateDoors.TryGetValue(o.Key, out var t) && t.Script.LockpickModifier != null && !door.IsJammed)
                    && (!door.Scripted || world.Current.Doors.TemplateDoors.TryGetValue(o.Key, out var u) && !u.TrapArmed)
                    ? new(door.Flags | DoorSession.OpenDoorMask, door.OpenFlags | 1) : new(door.Flags, door.OpenFlags)
                : new ObjectTraversalState(o.Header.Flags, o.State.TryGetValue("openFlags", out int f) ? f : null));
            HexRoute? Best(HexNavigation nav) => targets.Select(t => nav.FindRoute(world.Location.Hex, t))
                .Where(r => r.Status == RouteStatus.Ready).OrderBy(r => r.Tiles.Length).FirstOrDefault();
            bool placed = false;
            for (int guard = 0; !targets.Contains(world.Location.Hex); guard++)
            {
                if (guard > 30) throw new InvalidOperationException($"{leg}: the walk did not converge.");
                if (Best(world.Current.Doors.Navigation(elevation)) is { } direct) { world.Current.Travel.MoveTo(direct.Tiles[^1]); break; }
                if (Best(Openable()) is not { } route)
                {
                    if (!allowPlacement) throw new InvalidOperationException($"{leg}: no route from {world.Location}.");
                    world.Current.Travel.Arrive(world.Location with { Hex = targets[0] }); placed = true; break;
                }
                // The first closed door along the route: walk next to it, pick it if locked, open it.
                int index = Array.FindIndex(route.Tiles, t => world.Current.Map.AllObjects.Any(o => o.Header.Tile == t && o.Header.Elevation == elevation
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false }));
                if (index <= 0) throw new InvalidOperationException($"{leg}: the open-door route disagrees with live navigation at {world.Location}.");
                MapObject door = world.Current.Map.AllObjects.First(o => o.Header.Tile == route.Tiles[index] && o.Header.Elevation == elevation
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false });
                world.Current.Travel.MoveTo(route.Tiles[index - 1]);
                string script = world.Current.Map.ScriptBindings.FirstOrDefault(b => b.Sid == door.Header.Sid)?.Program.Path ?? "-";
                if (world.Current.Doors.Get(door.Key)!.IsLocked)
                {
                    var pick = world.Current.Doors.UseLockpick(door.Key, world.Location.Hex, elevation, false, _ => SkillRollOutcome.Success);
                    if (pick.Status != DoorUseStatus.Ready) throw new InvalidOperationException($"{leg}: lockpick on {door.Header.Tile} {script}: {pick.Status}.");
                    pickedXp += pick.ExperienceAwarded;
                    opened.Add($"{door.Header.Tile} {script} picked +{pick.ExperienceAwarded} XP");
                }
                else opened.Add($"{door.Header.Tile} {script}");
                var toggle = world.Current.Doors.Toggle(door.Key, world.Location.Hex, elevation, false);
                if (toggle != DoorUseStatus.Ready) throw new InvalidOperationException($"{leg}: door {door.Header.Tile} {script}: {toggle}.");
            }
            onFoot.Add(new { Leg = leg, world.CurrentMap, Elevation = elevation, From = from, To = world.Location.Hex, Placed = placed, Doors = opened });
        }
        ExitOption TakeExit(int to, bool allowPlacement = true)
        {
            var origin = world.Location;
            int[] hexes = Exits(to).Where(e => world.Current.Travel.CanArrive(origin with { Hex = e.Header.Tile })).Select(e => e.Header.Tile).ToArray();
            if (hexes.Length == 0) throw new InvalidOperationException($"No usable exit grid from map {world.CurrentMap} to {to}.");
            Reach($"{world.CurrentMap}→{to} exit", hexes, allowPlacement);
            var option = world.InspectExit(false);
            if (option.Status is not (ExitStatus.Ready or ExitStatus.UnavailableMap or ExitStatus.WorldMap))
                throw new InvalidOperationException($"The exit grid at {world.Location} to {to}: {option.Status}.");
            return to == TempleTravel.WorldMapDestination || to == 0 ? option : world.UseExit(false);
        }
        ActorLocation ExitArrival(int to)
        {
            var exit = Exits(to).First();
            return new(to, exit.State["destinationElevation"], exit.State["destinationTile"], exit.State["destinationRotation"]);
        }
        ExitOption TakeLadder(int tile, bool allowPlacement = true)
        {
            var ladder = world.Ladders.Single(o => o.Header.Tile == tile);
            int[] beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(tile, d)).OfType<int>()
                .Where(h => world.Current.Travel.CanArrive(world.Location with { Hex = h })).ToArray();
            Reach($"{world.CurrentMap} ladder {tile}", beside, allowPlacement);
            ladderRotation = world.Location.Rotation;
            return world.UseLadder(ladder.Key, false);
        }
        static ActorLocation Packed(MapObject ladder, int map, int rotation)
        {
            int built = ladder.State["destinationBuiltTile"];
            return new(map, (built >> 29) & 7, built & 0x3FFFFFF, rotation);
        }
        ActorLocation LadderArrival(int tile, int currentMap)
        {
            var ladder = world.Ladders.Single(o => o.Header.Tile == tile);
            int map = ladder.State["destinationMap"];
            // Map 0 keeps the rotation the dude has on arrival beside the ladder (-1: taken from the walk, checked in Leg).
            return map == 0 ? Packed(ladder, currentMap, -1) : Packed(ladder, map, (ladder.State["destinationBuiltTile"] >> 26) & 7);
        }

        object RatQuest()
        {
            const int downtown = PrologueWorldMap.Downtown, mall = PrologueWorldMap.Mall, caves = PrologueWorldMap.RatCaves;
            const int questGlobal = 390, karmaGlobal = 0, reputationGlobal = 48, reward = 300;
            const int bossPid = 0x01000135, bossSid = 0x04000029, throne = 25486;
            const int manhole = 10690, caveDown = 20090, caveUp = 18712, mallLadder = 16748;
            int Global(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            int[] Beside(int tile) => Enumerable.Range(0, 6).Select(i => FalloutGrid.Neighbor(tile, i)).OfType<int>().ToArray();
            MapObject Slim() => world.Current.Map.AllObjects.Single(o => world.Current.Map.ScriptBindings.Any(b =>
                b.Sid == o.Header.Sid && b.Program.Path == "scripts/kcslim.int"));
            ScriptTalkView Choose(ScriptTalkView view, string procedure)
            {
                int index = Array.IndexOf(view.OptionProcedureNames, procedure);
                if (index < 0) throw new InvalidOperationException($"Slim did not offer {procedure}: {view.Stop} {view.Problem}; {string.Join(", ", view.OptionProcedureNames)}.");
                return world.ChooseScriptTalk(index) ?? throw new InvalidOperationException($"Slim's conversation vanished after {procedure}.");
            }

            var mallEntry = ExitArrival(mall);
            Leg("rat quest Downtown→Mall", TakeExit(mall, allowPlacement: false), mallEntry);
            var slim = Slim();
            Reach("walk to Slim for the rat quest", Beside(slim.Header.Tile), allowPlacement: false);
            int karmaBefore = Global(karmaGlobal), repBefore = Global(reputationGlobal), xpBefore = world.Experience, pickedBefore = pickedXp;
            world.ScriptRandom = (min, _) => min;
            var talk = world.BeginScriptTalk(slim.Key, false) ?? throw new InvalidOperationException("Slim refused the rat quest conversation.");
            string[] offer = { "Node008", "Node023", "Node024", "Node24a", "Node920", "Node999" };
            foreach (string procedure in offer) talk = Choose(talk, procedure);
            if (talk.Stop != IntDialogueStop.Halted || Global(questGlobal) != 1 || world.Experience != xpBefore
                || world.Carried.Where(i => i.Source.Header.Pid == 298).Sum(i => i.Quantity) != 1)
                throw new InvalidOperationException($"Slim's rat quest offer did not finish without a reward: {talk.Stop} {talk.Problem}.");
            world = Saved("Slim assigned the rat quest");

            var fights = new List<object>();
            int combatXp = 0, bossXp = 0;
            bool IsRatKey(string key) => world.Current.Map.AllObjects.Any(o => o.Key == key
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path is "scripts/zclrat.int" or "scripts/kcratgod.int"));
            void ResolveRats()
            {
                for (int guard = 0; world.FindEncounter(world.Location) is { } encounter; guard++)
                {
                    if (guard >= 20 || !IsRatKey(encounter.InitiatorKey))
                        throw new InvalidOperationException($"Unexpected or repeated non-rat encounter during the quest: {encounter.InitiatorKey}.");
                    var dice = new KlamathTalkReport.FightDice();
                    var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
                    int actions = KlamathTalkReport.FightToCompletion(fight, dice, (actor, targets) => targets
                        .Where(c => !c.Passive && IsRatKey(c.Id)).OrderByDescending(c => c.Pid == bossPid)
                        .ThenBy(c => FalloutGrid.Distance(actor.Hex, c.Hex)).FirstOrDefault());
                    var killed = fight.Log.OfType<CombatantDied>().ToArray();
                    int xp = world.Experience, engineAward = killed.Sum(d => d.Experience);
                    var ruler = killed.SingleOrDefault(d => fight.Combatants.Single(c => c.Id == d.CombatantId).Pid == bossPid);
                    if (!fight.Turn.Over || killed.Length == 0 || killed.Any(d => d.KillerId != "player" || !IsRatKey(d.CombatantId))
                        || world.CommitCombat(fight) != CombatCommitStatus.Ready
                        || world.Experience != xp + engineAward + (ruler == null ? 0 : reward))
                        throw new InvalidOperationException($"The rat fight did not commit ordinary player kills and the expected award ({actions} actions). "
                            + string.Join(" | ", fight.Log.Where(e => e is CombatantFleeing or CombatantDied or AttackResolved).TakeLast(8)));
                    if (ruler != null)
                    {
                        if (bossXp != 0 || ruler.Experience != 220 || !fight.Log.OfType<AttackResolved>()
                            .Any(a => a.AttackerId == "player" && a.TargetId == ruler.CombatantId && a.Damage > 0))
                            throw new InvalidOperationException("Keeng Ra'at did not yield his verified 220 engine XP from a normal player attack.");
                        bossXp = ruler.Experience;
                    }
                    combatXp += engineAward;
                    fights.Add(new { Map = world.CurrentMap, Elevation = world.Location.Elevation, encounter.InitiatorKey, Actions = actions,
                        Defeated = killed.Select(k => k.CombatantId).ToArray(), CombatExperience = engineAward, BossReward = ruler == null ? 0 : reward });
                }
            }
            void Climb(int tile, string label)
            {
                var expected = LadderArrival(tile, world.CurrentMap);
                Leg(label, TakeLadder(tile, allowPlacement: false), expected);
                if (world.CurrentMap is mall or caves) ResolveRats();
            }

            object Collapse(MapObject ruler)
            {
                const int floorUp = 17072, floorDown = 14918, shelfHex = 15885, dynamitePid = 51, activeDynamitePid = 206;
                const int plantHex = 17898, safeHex = 17306, collapseAward = 600, delay = 30;
                int xpBeforeCollapse = world.Experience, combatBefore = combatXp, pickedBeforeCollapse = pickedXp;
                var supports = world.Current.Map.AllObjects.Where(o => world.Current.Map.ScriptBindings
                    .Any(b => b.Sid == o.Header.Sid && b.Program.Path is "scripts/ktcavn1.int" or "scripts/ktcavn2.int" or "scripts/ktcavn3.int" or "scripts/ktcavn4.int")).ToArray();
                if (supports.Length != 4 || world.RatCaveRubble(caves).Length != 0 || world.IsDefeated(caves, ruler.Key))
                    throw new InvalidOperationException("The Rat Caves collapse branch did not start with the native supports and Keeng intact.");
                Climb(floorUp, "collapse quest reach the supply floor");
                var shelf = world.Current.Map.AllObjects.Single(o => o.Header.Tile == shelfHex && o.Header.Elevation == 1
                    && o.Inventory.Any(e => e.Object.Header.Pid == dynamitePid));
                var nativeItem = shelf.Inventory.Single(e => e.Object.Header.Pid == dynamitePid);
                Reach("walk to the original dynamite shelf", Beside(shelfHex), allowPlacement: false);
                if (world.TakeItem(shelf.Key, nativeItem.Object.Key, 1, false) != ItemTakeStatus.Ready)
                    throw new InvalidOperationException("The Rat Caves shelf did not yield its native dynamite.");
                Climb(floorDown, "collapse quest return to the support floor");
                var dynamite = world.Carried.Single(i => i.Source.Key == nativeItem.Object.Key && i.Source.Header.Pid == dynamitePid);
                Reach("walk to the rat-cave support blast point", new[] { plantHex }, allowPlacement: false);
                var navigation = world.Current.Doors.Navigation(2);
                var proposed = ExplosiveUseProposal.Create(world, dynamite, 60, SkillRollOutcome.Success, false);
                if (proposed.Status != ExplosiveProposalStatus.Ready || proposed.Plan is not { ActivePid: activeDynamitePid, MinimumDamage: 30, MaximumDamage: 50 } plan
                    || world.CommitExplosiveUse(plan, false) is not { Status: ExplosiveCommitStatus.Ready, Use: { } placed })
                    throw new InvalidOperationException($"The native dynamite could not be armed at the support: {proposed.Status}.");
                Reach("retreat from the dynamite and the support chain", new[] { safeHex }, allowPlacement: false);
                if (FalloutGrid.Distance(world.Location.Hex, plan.Placement.Hex) <= plan.SceneryRadius)
                    throw new InvalidOperationException("The documented safe hex is inside the explosive radius.");
                int[] Stages() => Enumerable.Range(0, 4).Select(i => world.ScriptVariable(IntVariableScope.Map, i, caves)).ToArray();
                if (!Stages().SequenceEqual(new[] { 0, 0, 0, 0 })) throw new InvalidOperationException("The native supports were not intact before the blast.");
                int fuse = plan.Schedule.DelayTicks;
                if (world.AdvanceTime(fuse - 1).Died || world.AdvanceUseTime(fuse - 1).Due.Length != 0)
                    throw new InvalidOperationException("The dynamite became due before its authenticated fuse.");
                world = Saved("a tick before the rat-cave dynamite was due");
                if (world.AdvanceTime(1).Died || world.AdvanceUseTime(1).Due.SingleOrDefault()?.Allocation.Id != placed.Allocation.Id
                    || world.CompleteDueUse(placed.Allocation.Id) != ItemUseStatus.Ready
                    || world.Carried.Any(i => i.Source.Key == dynamite.Source.Key))
                    throw new InvalidOperationException("The native dynamite did not reach and consume its one due event.");
                var blast = world.ApplyExplosion(plan.Placement, plan.SceneryRadius, plan.MinimumDamage, plan.MaximumDamage,
                    0, new SeededCombatRandom(7), out bool playerDied);
                if (playerDied || blast.Hits.Length > 0 || Stages().All(stage => stage == 0) || world.DueItemUses.Length != 0)
                    throw new InvalidOperationException("The planted dynamite did not start the scenery chain from a safe retreat.");
                var pending = Stages();
                world = Saved("the first pending rat-cave support collapse");
                if (!Stages().SequenceEqual(pending)) throw new InvalidOperationException("The first support timer was lost on reload.");
                world.AdvanceTime(delay - 1);
                if (!Stages().SequenceEqual(pending)) throw new InvalidOperationException("The first support collapsed before its 30-tick event.");
                world.AdvanceTime(1);
                var afterFirst = Stages();
                if (afterFirst.SequenceEqual(pending)) throw new InvalidOperationException("The first support event did not progress at its 30-tick boundary.");
                world = Saved("between rat-cave support timers");
                if (!Stages().SequenceEqual(afterFirst)) throw new InvalidOperationException("Reload lost the partially collapsed support chain.");

                var stages = new List<int[]> { pending, afterFirst };
                for (int wave = 0; wave < 2; wave++)
                {
                    if (world.AdvanceTime(delay).Died) throw new InvalidOperationException("The player died from the support chain at the verified safe hex.");
                    stages.Add(Stages());
                }
                int[][] expectedStages = { new[] { 0, 0, 0, 1 }, new[] { 1, 0, 0, 1 }, new[] { 1, 0, 1, 1 }, new[] { 1, 1, 1, 1 } };
                if (stages.Where((stage, i) => !stage.SequenceEqual(expectedStages[i])).Any())
                    throw new InvalidOperationException("The supports did not fall in their original order.");
                var rubble = world.RatCaveRubble(caves);
                var rubbleNavigation = world.Current.Doors.Navigation(2);
                int blockedByRubble = rubble.Select(r => r.Header.Tile).Distinct().Count(h => navigation.Walkable(h) && !rubbleNavigation.Walkable(h));
                if (rubble.Length != 78 || blockedByRubble == 0 || Stages().Any(s => s != 1)
                    || supports.Any(s => (world.EffectiveObject(caves, s).Header.Flags & HexNavigation.Hidden) == 0))
                    throw new InvalidOperationException("The completed support chain did not project rubble into native navigation.");
                void Collapsed()
                {
                    if (Global(questGlobal) != 2 || world.IsDefeated(caves, ruler.Key)
                        || Global(karmaGlobal) != karmaBefore + 50 || Global(reputationGlobal) != repBefore + 5
                        || world.Experience != xpBeforeCollapse + (combatXp - combatBefore) + (pickedXp - pickedBeforeCollapse) + collapseAward
                        || !world.RatCaveRubble(caves).Select(r => r.Key).Order().SequenceEqual(rubble.Select(r => r.Key).Order()))
                        throw new InvalidOperationException("The collapse did not preserve GVAR 390, rubble and the distinct 600 XP award.");
                }
                Collapsed();
                world = Saved("the fully collapsed Rat Caves supports");
                world.AdvanceTime(300);
                Collapsed();
                if ((world.EffectiveObject(caves, ruler).Header.Flags & HexNavigation.Hidden) != 0)
                    throw new InvalidOperationException("The collapse removed Keeng before the next map entry.");
                Climb(caveUp, "collapse quest climb from the rubble map");
                Climb(mallLadder, "collapse quest ladder out to the Mall");
                Reach("return to Slim after the collapse", Beside(slim.Header.Tile), allowPlacement: false);
                ResolveRats();
                world.ScriptRandom = (min, _) => min;
                var acknowledgement = world.BeginScriptTalk(slim.Key, false);
                if (acknowledgement is not { Stop: IntDialogueStop.Halted } || !acknowledgement.Lines.Contains(profile.Message(85, 400), StringComparer.Ordinal))
                    throw new InvalidOperationException("Slim did not acknowledge the collapse outcome.");
                Climb(manhole, "enter the collapsed Rat Caves again");
                if ((world.EffectiveObject(caves, ruler).Header.Flags & HexNavigation.Hidden) == 0)
                    throw new InvalidOperationException("A new Rat Caves entry did not remove Keeng after the collapse.");
                world = Saved("the collapsed cave after Keeng was removed");
                if ((world.EffectiveObject(caves, ruler).Header.Flags & HexNavigation.Hidden) == 0)
                    throw new InvalidOperationException("Reload brought back Keeng after the cave removed him.");
                Climb(mallLadder, "leave the re-entered Rat Caves");
                Collapsed();
                var returnToTown = ExitArrival(downtown);
                Leg("collapse quest Mall→Downtown", TakeExit(downtown, allowPlacement: false), returnToTown);
                world = Saved("returning to Downtown after the collapse");
                Collapsed();
                return new { Status = "RAT_CAVES_COLLAPSE_OK", Shelf = shelf.Key, Dynamite = nativeItem.Object.Key, Plan = plan.Placement,
                    Safe = safeHex, TimedStages = stages, Rubble = rubble.Length, NewlyBlockedHexes = blockedByRubble,
                    Experience = collapseAward, CombatExperience = combatXp - combatBefore, QuestState = Global(questGlobal),
                    ReturnedToDowntown = returnToTown, Restored = true, SlimAcknowledged = true };
            }

            ResolveRats();
            Climb(manhole, "rat quest Mall manhole");
            Climb(caveDown, "rat quest descend to the lower cave");
            var boss = world.Current.Map.AllObjects.Single(o => o.Header is { Pid: bossPid, Sid: bossSid, Tile: throne, Elevation: 2 }
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kcratgod.int"));
            var combatRoute = world;
            int combatRouteDoorXp = pickedXp, combatRouteFightXp = combatXp, combatRouteFightCount = fights.Count;
            world = Saved("forking the two native Rat Caves outcomes");
            object collapse = Collapse(boss);
            world = combatRoute;
            pickedXp = combatRouteDoorXp;
            combatXp = combatRouteFightXp;
            fights.RemoveRange(combatRouteFightCount, fights.Count - combatRouteFightCount);
            int walked = 0;
            while (!world.IsDefeated(caves, boss.Key) && walked++ < 200)
            {
                var nav = world.Current.Doors.Navigation(world.Location.Elevation);
                var reach = nav.ReachableFrom(world.Location.Hex);
                var approach = Enumerable.Range(0, 40000).Where(h => reach.Distance(h) > 0 && !nav.IsExit(h)
                    && FalloutGrid.Distance(h, boss.Header.Tile) == 2).OrderBy(h => reach.Distance(h)).FirstOrDefault(-1);
                if (approach < 0 || nav.FindRoute(world.Location.Hex, approach) is not { Status: RouteStatus.Ready } path)
                    throw new InvalidOperationException("No native route to the edge of Keeng Ra'at's multihex footprint.");
                world.Current.Travel.MoveTo(path.Tiles[1]);
                ResolveRats();
            }
            if (!world.IsDefeated(caves, boss.Key) || bossXp != 220)
                throw new InvalidOperationException("The native lower cave route did not reach and defeat Keeng Ra'at.");
            var body = world.Defeated.Single(d => d.Map == caves && d.Key == boss.Key);
            void Completed()
            {
                if (Global(questGlobal) != 2 || Global(karmaGlobal) != karmaBefore + 50 || Global(reputationGlobal) != repBefore + 5
                    || world.Experience != xpBefore + (pickedXp - pickedBefore) + combatXp + reward
                    || world.Defeated.SingleOrDefault(d => d.Map == caves && d.Key == boss.Key) != body)
                    throw new InvalidOperationException($"The rat quest did not preserve its body, reputation and one reward "
                        + $"(G390={Global(questGlobal)}, karma={Global(karmaGlobal)}, reputation={Global(reputationGlobal)}, XP={world.Experience}).");
            }
            Completed();
            world = Saved("Keeng Ra'at defeated in the lower Rat Caves");
            Completed();
            var defeatedCheckpoint = world.Capture(catalog.Source.Sha256);
            var scriptState = defeatedCheckpoint.Script ?? throw new InvalidOperationException("The defeated Keeng save lacks its script state.");
            var forged = defeatedCheckpoint with
            {
                Script = scriptState with { Globals = scriptState.Globals.Select(g => g.Index == questGlobal ? g with { Value = 1 } : g).ToArray() }
            };
            bool rejected = false;
            try
            {
                WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(forged)), catalog.Source.Sha256,
                    world.InitialMap, aiPackets: aiPackets, scriptProfile: () => profile);
            }
            catch (InvalidDataException e) when (e.Message.Contains("Checkpoint rat quest state", StringComparison.Ordinal)) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("A checkpoint with Keeng Ra'at's corpse accepted an unfinished quest state.");
            Climb(caveUp, "rat quest ascend from the lower cave");
            Climb(mallLadder, "rat quest ladder out to the Mall");
            Reach("return to Slim after Keeng Ra'at", Beside(slim.Header.Tile), allowPlacement: false);
            ResolveRats();
            world.ScriptRandom = (min, _) => min;
            talk = world.BeginScriptTalk(slim.Key, false) ?? throw new InvalidOperationException("Slim refused his verified post-quest interaction.");
            if (talk.Stop != IntDialogueStop.Halted || !talk.Lines.Contains(profile.Message(85, 400), StringComparer.Ordinal))
                throw new InvalidOperationException($"Slim did not finish the post-quest acknowledgement: {talk.Stop} {talk.Problem}.");
            Completed();
            var downtownReturn = ExitArrival(downtown);
            Leg("rat quest Mall→Downtown", TakeExit(downtown, allowPlacement: false), downtownReturn);
            world = Saved("returning to Downtown after Keeng Ra'at");
            Completed();
            return new { Status = "KEENG_RAAT_QUEST_OK", Offer = offer, Key = boss.Key, OriginalHex = throne, Body = body,
                CombatExperience = combatXp, BossCombatExperience = bossXp, QuestExperience = reward, Karma = 50, Reputation = 5,
                QuestState = Global(questGlobal), Fights = fights, EnteredMall = mallEntry, ReturnedToDowntown = downtownReturn,
                SlimAcknowledged = true, RepeatedReward = false, ContradictorySaveRejected = true, Restored = true, Collapse = collapse };
        }

        Saved("start");
        // Downtown's exit grids (Mall, Trapping Caves, Canyon) and each map's way back.
        foreach (int to in new[] { PrologueWorldMap.Mall, PrologueWorldMap.TrappingCaves, PrologueWorldMap.Canyon })
        {
            var there = ExitArrival(to);
            Leg($"9→{to}", TakeExit(to), there);
            var back = ExitArrival(PrologueWorldMap.Downtown);
            Leg($"{to}→9", TakeExit(PrologueWorldMap.Downtown), back);
        }
        object? ratQuest = rpu ? RatQuest() : null;
        // The Mall's manhole and ladder into the Rat Caves; every Rat Caves ladder; up again to the Mall.
        var mall = ExitArrival(PrologueWorldMap.Mall);
        Leg("9→10 (again)", TakeExit(PrologueWorldMap.Mall), mall);
        var ladderRoutes = new List<object>();
        foreach (int tile in new[] { 10690, 13469 })
        {
            if (world.CurrentMap != PrologueWorldMap.Mall) throw new InvalidOperationException("The Rat Caves route left the Mall.");
            var expected = unavailable.Contains(PrologueWorldMap.RatCaves) ? null : LadderArrival(tile, PrologueWorldMap.Mall);
            Leg($"10 ladder {tile}→11", TakeLadder(tile), expected);
            if (expected == null) break;
            if (tile == 10690)
            {
                // Elevation 0: down to 2, then the elevation-2 ladder back to 0, then up to the Mall.
                foreach (int rung in new[] { 20090, 18712 })
                {
                    var arrival = LadderArrival(rung, PrologueWorldMap.RatCaves);
                    Leg($"11 ladder {rung}", TakeLadder(rung), arrival);
                }
                var up16748 = LadderArrival(16748, PrologueWorldMap.RatCaves);
                Leg("11 ladder 16748→10", TakeLadder(16748), up16748);
            }
            else
            {
                // Elevation 1: down to 2, the elevation-2 ladder up to 1, then up to the Mall.
                foreach (int rung in new[] { 14918, 17072 })
                {
                    var arrival = LadderArrival(rung, PrologueWorldMap.RatCaves);
                    Leg($"11 ladder {rung}", TakeLadder(rung), arrival);
                }
                var up13478 = LadderArrival(13478, PrologueWorldMap.RatCaves);
                Leg("11 ladder 13478→10", TakeLadder(13478), up13478);
            }
            ladderRoutes.Add(tile);
        }
        var fromMall = ExitArrival(PrologueWorldMap.Downtown);
        Leg("10→9", TakeExit(PrologueWorldMap.Downtown), fromMall);

        // load_map(14, 13) from kcdunton Node975 / kctorr Node020: the Grazing Area at its own entering location, and back.
        var grazing = world.LoadMapFromScript(PrologueWorldMap.Grazing);
        if (unavailable.Contains(PrologueWorldMap.Grazing)) Leg("load_map 14", grazing, null);
        else
        {
            var entry = Load(PrologueWorldMap.Grazing).Prefix.Header;
            Leg("load_map 14", grazing, new(PrologueWorldMap.Grazing, entry.EnteringElevation, entry.EnteringTile, entry.EnteringRotation));
            var fromGrazing = ExitArrival(PrologueWorldMap.Downtown);
            Leg("14→9", TakeExit(PrologueWorldMap.Downtown), fromGrazing);
        }

        // World map from both kinds of Downtown world exits, then the town entrances opened by the visits.
        var worldExits = new List<object>();
        // The map 0 exit grids exist only in the RPU kladwtwn; each kind present is taken, the Mall then the Trapping Caves entered.
        int[] kinds = new[] { TempleTravel.WorldMapDestination, 0 }.Where(k => Exits(k).Length > 0).ToArray();
        for (int k = 0; k < kinds.Length; k++)
        {
            int kind = kinds[k];
            var status = TakeExit(kind).Status;
            if (status != ExitStatus.WorldMap || !world.OpenWorldMap(false) || world.WorldMapPosition != PrologueWorldMap.Klamath)
                throw new InvalidOperationException($"Downtown's map {kind} exit grid did not open the world map at Klamath ({status}).");
            Saved($"world map via {kind}");
            worldExits.Add(new { DestinationMap = kind, Status = status.ToString(), world.WorldMapPosition });
            var entrance = k == 0 ? PrologueWorldMap.Mall : PrologueWorldMap.TrappingCaves;
            var header = Load(entrance).Prefix.Header;
            var arrival = world.EnterWorldMapArea(PrologueWorldMap.KlamathArea, entrance)
                ?? throw new InvalidOperationException($"The visited entrance of map {entrance} did not open.");
            if (arrival != new ActorLocation(entrance, header.EnteringElevation, header.EnteringTile, header.EnteringRotation))
                throw new InvalidOperationException($"Entrance {entrance} did not use the map's entering location.");
            legs.Add(new { Leg = $"town entrance {entrance}", Status = "Ready", Arrival = (ActorLocation?)arrival, Unavailable = false });
            Saved($"entrance {entrance}");
            var home = ExitArrival(PrologueWorldMap.Downtown);
            Leg($"{entrance}→9", TakeExit(PrologueWorldMap.Downtown), home);
        }
        var entrances = PrologueWorldMap.KlamathEntrances.Select(e => new { e.Index, e.Map, e.InitiallyOn, e.OnTownMap, Open = world.KlamathEntranceOpen(e.Map) }).ToArray();
        if (entrances.Any(e => e.Open != (e.OnTownMap && (e.InitiallyOn || world.EnteredMaps.Contains(e.Map)))))
            throw new InvalidOperationException("A Klamath town entrance opened without a visit.");

        const string ardinProgram = ScriptDialogueProfile.ArdinProgram;
        const int downtown = PrologueWorldMap.Downtown, caveMap = PrologueWorldMap.ToxicCaves, caveArea = PrologueWorldMap.ToxicCavesArea;
        object? toxicTrip = null;
        bool toxicWorldClosed;
        if (profile.Program(ardinProgram) != null)
        {
            var entrancesFile = data.Read("data/city.txt");
            var caveEntrance = KlamathAudit.Entrances(Encoding.Latin1.GetString(entrancesFile.Bytes), caveArea).Single();
            if (caveEntrance is not { Index: 0, On: true, Elevation: -1, Tile: -1 } || caveEntrance.LookupName != catalog.Get(caveMap).Name)
                throw new InvalidOperationException("The installed city.txt does not point area 23's entrance to the cave MAP start.");
            var caveCenter = PrologueWorldMap.ToxicCavesPosition;
            if (caveCenter != new WorldMapPoint(330, 107) || PrologueWorldMap.AreaAt(caveCenter, toxicCavesKnown: true) != caveArea)
                throw new InvalidOperationException("The Toxic Caves are not identified at the authentic city.txt point.");

            bool CaveKnown() => world.WorldMapAreaKnown(caveArea) && world.KnownAreas.Contains(caveArea);
            void Open(int exit, WorldMapPoint expected)
            {
                if (TakeExit(exit, allowPlacement: false).Status != ExitStatus.WorldMap || !world.OpenWorldMap(false)
                    || world.WorldMapPosition != expected)
                    throw new InvalidOperationException($"Native world-map exit {exit} did not open at {expected}.");
            }
            void March(WorldMapPoint target, bool saveMidway = false)
            {
                if (!world.SetWorldMapTarget(target)) throw new InvalidOperationException($"Could not set a world-map route to {target}.");
                long initial = world.WorldMapTravelTicks;
                if (saveMidway)
                {
                    if (world.MarchWorldMap(8) is not { Ticks: > 0, Died: false } || world.WorldMapTarget != target)
                        throw new InvalidOperationException("The world-map march did not start before the checkpoint.");
                    world = Saved($"travelling towards {target}");
                }
                for (int guard = 0; world.WorldMapTarget != null && guard < 20; guard++)
                    if (world.MarchWorldMap(25).Died) throw new InvalidOperationException("The player died during a Toxic Caves march.");
                if (world.WorldMapPosition != target || world.WorldMapTarget != null || world.WorldMapTravelTicks <= initial)
                    throw new InvalidOperationException($"The world-map march could not reach {target}.");
            }
            ActorLocation Enter(int area, int mapId)
            {
                var header = Load(mapId).Prefix.Header;
                var expected = new ActorLocation(mapId, header.EnteringElevation, header.EnteringTile, header.EnteringRotation);
                if (world.EnterWorldMapArea(area, mapId) != expected || world.Location != expected || world.OnWorldMap)
                    throw new InvalidOperationException($"Area {area} did not enter map {mapId} at its native arrival.");
                return world.Location;
            }

            Open(TempleTravel.WorldMapDestination, PrologueWorldMap.Klamath);
            March(caveCenter);
            if (world.WorldMapAreaKnown(caveArea) || world.KnownAreas.Contains(caveArea) || world.WorldMapAreaAtPosition == caveArea
                || world.EnterWorldMapArea(caveArea, caveMap) != null || world.EnteredMaps.Contains(caveMap))
                throw new InvalidOperationException("The Toxic Caves were discoverable or enterable before Ardin's dialogue.");
            world = Saved("visiting the undiscovered Toxic Caves coordinate");
            if (world.WorldMapAreaKnown(caveArea) || world.EnterWorldMapArea(caveArea, caveMap) != null)
                throw new InvalidOperationException("Reload opened the undiscovered Toxic Caves.");
            March(PrologueWorldMap.Klamath);
            Enter(PrologueWorldMap.KlamathArea, downtown);

            var ardin = world.Current.Map.AllObjects.Single(o => o.Header.Pid == 0x0100003B && o.Header.Sid == 0x04000015
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == ardinProgram));
            Reach("walk to Ardin", Enumerable.Range(0, 6).Select(i => FalloutGrid.Neighbor(ardin.Header.Tile, i)).OfType<int>().ToArray(), allowPlacement: false);
            var talk = world.BeginScriptTalk(ardin.Key, false) ?? throw new InvalidOperationException("Ardin did not open the verified dialogue.");
            ScriptTalkView Choose(ScriptTalkView view, string procedure)
            {
                int index = Array.IndexOf(view.OptionProcedureNames, procedure);
                if (index < 0) throw new InvalidOperationException($"{view.Speaker} did not offer {procedure}: {view.Stop} {view.Problem}; {string.Join(", ", view.OptionProcedureNames)}.");
                return world.ChooseScriptTalk(index) ?? throw new InvalidOperationException($"{view.Speaker}'s dialogue vanished after {procedure}.");
            }
            string[] route = { "Node008", "Node023", "Node024", "Node025" };
            foreach (string procedure in route) talk = Choose(talk, procedure);
            if (talk.ReplyMessage != 350 || !talk.Open)
                throw new InvalidOperationException($"Ardin did not give the verified Toxic Caves reply: {talk.Stop} {talk.Problem}.");
            talk = Choose(talk, "Node970");
            if (talk.Stop == IntDialogueStop.AwaitingMessage) talk = world.ChooseScriptTalk(0)!;
            if (talk.Stop != IntDialogueStop.Halted || !CaveKnown() || world.ScriptVariable(IntVariableScope.GameGlobal, 197) != 1
                || world.ScriptVariable(IntVariableScope.ScriptLocal, 10, downtown, ardin.Header.Sid) != 1)
                throw new InvalidOperationException($"Ardin's Node025 did not make area 23 known: {talk.Stop} {talk.Problem}.");
            world = Saved("Ardin marked the Toxic Caves");
            if (!CaveKnown() || world.EnteredMaps.Contains(caveMap))
                throw new InvalidOperationException("Discovery was not preserved independently of visiting the Toxic Caves.");

            Open(TempleTravel.WorldMapDestination, PrologueWorldMap.Klamath);
            March(caveCenter, saveMidway: true);
            if (world.WorldMapAreaAtPosition != caveArea || world.EnterWorldMapArea(PrologueWorldMap.KlamathArea, caveMap) != null
                || world.EnterWorldMapArea(caveArea, downtown) != null)
                throw new InvalidOperationException("The Toxic Caves accepted a cross-area entrance.");
            var caveEntry = Enter(caveArea, caveMap);
            world = Saved("entering the Toxic Caves");

            var reach = world.Current.Doors.Navigation(caveEntry.Elevation).ReachableFrom(caveEntry.Hex);
            var mapZero = Exits(0).Select(o => new
            {
                o.Header.Tile, Reachable = reach.Distance(o.Header.Tile) >= 0,
                Status = world.InspectExitAt(o.Header.Elevation, o.Header.Tile, false).Status.ToString(),
            }).OrderBy(o => o.Tile).ToArray();
            if (mapZero.Length != 3 || mapZero.Any(o => o.Reachable) || mapZero.Count(o => o.Status == nameof(ExitStatus.WorldMap)) != 2)
                throw new InvalidOperationException("The map-0 exit marker audit differs from the RPU cave's native exit strip.");

            const int rescueGlobal = 197, escortLocal = 10, karma = 0, localReputation = 48, safetyHex = 18335;
            const int downStairs = 20879, upLadder = 15148;
            if (world.SmileyRescued || world.SmileyEscort != null)
                throw new InvalidOperationException("Smiley was already following or rescued on the first cave entry.");
            var lowerCave = new ActorLocation(caveMap, 1, 15348, 0);
            var descent = TakeLadder(downStairs, allowPlacement: false);
            if (descent.Status != ExitStatus.Ready || world.Location != (lowerCave with { Rotation = ladderRotation }))
                throw new InvalidOperationException($"The native cave stairs did not reach elevation 1: {descent.Status} at {world.Location}.");
            lowerCave = world.Location;
            var smiley = world.Current.Map.AllObjects.Single(o => o.Header.Pid == 0x0100005F && o.Header.Sid == 0x04000002
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kcsmiley.int"));
            int[] Beside(int tile) => Enumerable.Range(0, 6).Select(i => FalloutGrid.Neighbor(tile, i)).OfType<int>().ToArray();
            Reach("walk to cave Smiley", Beside(smiley.Header.Tile), allowPlacement: false);
            int experience = world.Experience;
            int Global(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            int startKarma = Global(karma), startReputation = Global(localReputation);
            int SmileyLocal() => world.ScriptVariable(IntVariableScope.ScriptLocal, escortLocal, caveMap, smiley.Header.Sid);
            talk = world.BeginScriptTalk(smiley.Key, false) ?? throw new InvalidOperationException("Smiley did not open the native cave dialogue.");
            string[] rescueDialogue = { "Node005", "Node007", "Node008", "Node009", "Node970" };
            foreach (string procedure in rescueDialogue) talk = Choose(talk, procedure);
            if (talk.Stop == IntDialogueStop.AwaitingMessage) talk = world.ChooseScriptTalk(0)!;
            if (talk.Stop != IntDialogueStop.Halted || SmileyLocal() != 1 || world.SmileyEscort is not { Map: caveMap, Elevation: 1 } escortStart
                || escortStart.Hex != smiley.Header.Tile || world.SmileyRescued || world.PartyMembers().Any(o => o.Key == smiley.Key) || world.Experience != experience)
                throw new InvalidOperationException($"Smiley did not start the cave escort without joining the party: {talk.Stop} {talk.Problem}.");
            world = Saved("Smiley following on elevation 1");
            if (world.SmileyEscort != escortStart || SmileyLocal() != 1 || world.SmileyRescued)
                throw new InvalidOperationException("Reload changed the active lower-cave escort.");

            var ladder = world.Ladders.Single(o => o.Header.Tile == upLadder);
            Reach("escort Smiley to the return ladder", Beside(upLadder), allowPlacement: false);
            if (world.SmileyEscort is not { Map: caveMap, Elevation: 1 } escortAtLadder || escortAtLadder.Hex == escortStart.Hex
                || FalloutGrid.Distance(world.Location.Hex, escortAtLadder.Hex) > 5)
                throw new InvalidOperationException("Smiley did not walk back through the lower cave to the return ladder.");
            var climb = world.UseLadder(ladder.Key, false);
            var surfaceArrival = world.Location;
            if (climb.Status != ExitStatus.Ready || surfaceArrival is not { Map: caveMap, Elevation: 0, Hex: 20880 }
                || world.SmileyEscort is not { Map: caveMap, Elevation: 0 } escortSurface
                || FalloutGrid.Distance(surfaceArrival.Hex, escortSurface.Hex) != 1)
                throw new InvalidOperationException($"The return ladder did not keep Smiley with the player: {climb.Status} at {surfaceArrival}.");
            world = Saved("Smiley following after changing elevation");
            if (world.SmileyEscort != escortSurface || SmileyLocal() != 1 || world.SmileyRescued)
                throw new InvalidOperationException("Reload changed the active surface escort.");

            Reach("walk Smiley to the safety sector", new[] { safetyHex }, allowPlacement: false);
            void Rescued(int status)
            {
                if (!world.SmileyRescued || world.SmileyEscort != null || Global(rescueGlobal) != status || SmileyLocal() != 0
                    || world.Experience != experience + 1000 || Global(karma) != startKarma + 75 || Global(localReputation) != startReputation + 8
                    || world.PartyMembers().Any(o => o.Key == smiley.Key))
                    throw new InvalidOperationException($"Smiley's rescue state and award diverged: G197={Global(rescueGlobal)}, "
                        + $"XP gained={world.Experience - experience}, karma={Global(karma)}, reputation={Global(localReputation)}.");
            }
            Rescued(2);
            var savedInSafety = world.EffectiveObject(caveMap, smiley);
            if (savedInSafety.Header.Elevation != 0 || FalloutGrid.Distance(savedInSafety.Header.Tile, safetyHex) >= 7)
                throw new InvalidOperationException("Smiley's rescue fired while the actual actor was outside the safety sector.");
            world = Saved("Smiley rescued inside the cave");
            Rescued(2);
            Open(TempleTravel.WorldMapDestination, caveCenter);
            int exitHex = world.Location.Hex;
            world = Saved("world map open from a Toxic Caves exit");
            if (!CaveKnown() || world.WorldMapPosition != caveCenter || !world.OnWorldMap)
                throw new InvalidOperationException("Reload lost the active world map anchored to the Toxic Caves.");
            if ((world.EffectiveObject(caveMap, smiley).Header.Flags & HexNavigation.Hidden) == 0)
                throw new InvalidOperationException("The rescued Smiley was still placed in the cave after leaving for the world map.");
            Rescued(2);
            March(PrologueWorldMap.Klamath, saveMidway: true);
            var returned = Enter(PrologueWorldMap.KlamathArea, downtown);
            var townSmiley = world.SmileyTownActor(downtown);
            if (townSmiley is not { Header: { Pid: 0x0100005F, Tile: 23686, Elevation: 0 } } || townSmiley.Key == smiley.Key
                || (townSmiley.Header.Flags & HexNavigation.Hidden) != 0)
                throw new InvalidOperationException("Downtown map entry did not create the separate Smiley at his native location.");
            world = Saved("returning from the Toxic Caves to Downtown");
            Rescued(3);
            if (world.SmileyTownActor(downtown) is not { } restoredSmiley || restoredSmiley.Key != townSmiley.Key
                || restoredSmiley.Header != townSmiley.Header || !CaveKnown() || !world.EnteredMaps.Contains(caveMap))
                throw new InvalidOperationException("Returning from the Toxic Caves lost the discovery or visit.");

            ScriptTalkView Finish(ScriptTalkView view, string goodbye = "Node999")
            {
                for (int step = 0; step < 10 && view.Open; step++)
                {
                    if (view.Stop == IntDialogueStop.AwaitingChoice)
                        view = Choose(view, goodbye);
                    else if (view.Stop == IntDialogueStop.AwaitingMessage)
                        view = world.ChooseScriptTalk(0) ?? throw new InvalidOperationException("The rescue conversation vanished after its message.");
                    else break;
                }
                if (view.Stop != IntDialogueStop.Halted)
                    throw new InvalidOperationException($"The rescue conversation did not finish: {view.Stop} {view.Problem}.");
                return view;
            }
            Reach("walk back to Ardin after the rescue", Beside(ardin.Header.Tile), allowPlacement: false);
            talk = world.BeginScriptTalk(ardin.Key, false) ?? throw new InvalidOperationException("Ardin did not acknowledge the rescue.");
            if (talk.ReplyMessage != 630) throw new InvalidOperationException($"Ardin's return reply was {talk.ReplyMessage}, expected 630.");
            talk = Choose(talk, "Node013");
            Finish(Choose(talk, "Node015"), "Node940");
            if (world.ScriptVariable(IntVariableScope.ScriptLocal, 10, downtown, ardin.Header.Sid) != 2)
                throw new InvalidOperationException("Ardin did not record the rescued Smiley in her dialogue.");
            Rescued(3);

            Reach("walk to rescued Smiley in Downtown", Beside(townSmiley.Header.Tile), allowPlacement: false);
            if (world.Sheet.Perks.Rank(Perk.GeckoSkinning) != 0) throw new InvalidOperationException("Gecko Skinning was already present before Smiley taught it.");
            talk = world.BeginScriptTalk(townSmiley.Key, false) ?? throw new InvalidOperationException("Downtown Smiley did not open his rescue dialogue.");
            talk = Choose(talk, "Node014");
            if (talk.OptionProcedureNames.Contains("Node012b")) talk = Choose(talk, "Node012b");
            Finish(talk);
            world = Saved("Smiley taught Gecko Skinning");
            if (world.Sheet.Perks.Rank(Perk.GeckoSkinning) != 1)
                throw new InvalidOperationException("Smiley's Gecko Skinning lesson did not survive save/load.");
            talk = world.BeginScriptTalk(townSmiley.Key, false) ?? throw new InvalidOperationException("Downtown Smiley did not answer after teaching Gecko Skinning.");
            if (talk.OptionProcedureNames.Contains("Node014")) throw new InvalidOperationException("Smiley offered Gecko Skinning a second time.");
            Finish(talk);
            Rescued(3);
            if (world.Sheet.Perks.Rank(Perk.GeckoSkinning) != 1)
                throw new InvalidOperationException("Talking to Smiley again changed the Gecko Skinning rank.");
            toxicTrip = new { Status = "TOXIC_CAVES_TRAVEL_OK", Ardin = ardin.Key, Dialogue = route, Area = caveArea, Position = caveCenter,
                RefusedBeforeDiscovery = true, KnownAfterDiscovery = true, CaveEntry = caveEntry, ExitHex = exitHex,
                CitySource = entrancesFile.Source, CityEntrance = caveEntrance, MapZeroMarkers = mapZero, Returned = returned, Restored = true,
                Smiley = new { Status = "SMILEY_RESCUE_OK", Key = smiley.Key, Dialogue = rescueDialogue, Descended = lowerCave,
                    EscortStart = escortStart, EscortAtLadder = escortAtLadder, SurfaceArrival = surfaceArrival, EscortOnSurface = escortSurface,
                    SafetyHex = safetyHex, SmileySafeAt = savedInSafety.Header.Tile, Experience = 1000, Karma = 75, Reputation = 8,
                    DowntownState = Global(rescueGlobal), DowntownActor = new { townSmiley.Key, townSmiley.Header.Tile, townSmiley.Header.Elevation },
                    ArdinAcknowledged = true, GeckoSkinning = world.Sheet.Perks.Rank(Perk.GeckoSkinning), Restored = true } };
            toxicWorldClosed = false;
        }
        else
        {
            if (data.ResolvedProfile == DataProfile.RestorationProject) throw new InvalidOperationException("The RPU Ardin dialogue did not verify.");
            // Vanilla standalone map inspection is still supported. This setup has no verified discovery.
            var toxic = new WorldSession(Load, PrologueWorldMap.CampaignMaps, caveMap);
            toxic.Current.Travel.Arrive(toxic.Location with { Hex = Load(caveMap).AllObjects.First(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017
                && o.State.GetValueOrDefault("destinationMap") == TempleTravel.WorldMapDestination && toxic.Current.Travel.CanArrive(toxic.Location with { Hex = o.Header.Tile })).Header.Tile });
            toxicWorldClosed = toxic.InspectExit(false).Status == ExitStatus.WorldMap && !toxic.OpenWorldMap(false);
            if (!toxicWorldClosed) throw new InvalidOperationException("Vanilla opened the Toxic Caves world-map route without a verified discovery.");
        }

        return new
        {
            Status = "KLAMATH_TRAVEL_OK", Unavailable = unavailable, Legs = legs, LadderRoutes = ladderRoutes, WorldExits = worldExits,
            OnFoot = onFoot, PickedExperience = pickedXp, world.Experience, TemplateDoors = templateDoors, Entrances = entrances, EnteredMaps = world.EnteredMaps, Saves = saves,
            RatQuest = ratQuest, ToxicCavesWorldMapClosed = toxicWorldClosed, ToxicCaves = toxicTrip,
        };
    }
}
