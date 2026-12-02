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
/// The RPU routes include both outcomes for Keeng Ra'at, Ardin's discovery, Smiley's rescue, geckos, goo, the Toxic Caves elevator,
/// the Sentry Bot and the Canyon's Mr. Handy and Vertibird keycard.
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

        // KLA-001 slice 29: item.msg 1/2 ("You gained/lost %d %s.") with stat.msg's name, as CE _perform_drug_effect prints them.
        string DrugLine(int change, int stat) => string.Format((profile.GameMessage("item", change < 0 ? 2 : 1) ?? "?").Replace("%d", "{0}").Replace("%s", "{1}"),
            Math.Abs(change), profile.GameMessage("stat", 100 + stat));
        WorldSession Saved(string leg, IReadOnlyList<int>? allowedMaps = null)
        {
            var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
            var loaded = WorldSession.Restore(Load, allowedMaps ?? PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, world.InitialMap,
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
        void Reach(string leg, int[] targets, bool allowPlacement = true, Func<bool>? onStep = null)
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
            bool Walk(int[] tiles)
            {
                if (onStep == null) { world.Current.Travel.MoveTo(tiles[^1]); return true; }
                foreach (int tile in tiles.Skip(1))
                {
                    world.Current.Travel.MoveTo(tile);
                    if (onStep()) return false;
                }
                return true;
            }
            bool placed = false;
            for (int guard = 0; !targets.Contains(world.Location.Hex); guard++)
            {
                if (guard > 30) throw new InvalidOperationException($"{leg}: the walk did not converge.");
                if (Best(world.Current.Doors.Navigation(elevation)) is { } direct)
                {
                    if (Walk(direct.Tiles)) break;
                    continue;
                }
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
                if (!Walk(route.Tiles[..index])) continue;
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
        ExitOption TakeLadder(int tile, bool allowPlacement = true, Func<bool>? onStep = null)
        {
            var ladder = world.Ladders.Single(o => o.Header.Tile == tile);
            int[] beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(tile, d)).OfType<int>()
                .Where(h => world.Current.Travel.CanArrive(world.Location with { Hex = h })).ToArray();
            Reach($"{world.CurrentMap} ladder {tile}", beside, allowPlacement, onStep);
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

            // KLA-001 slice 27: what the town says about the rats before and after the quest (GVAR 390 < 2 / = 2), in forks of
            // the route. kctrapr's talk_p_proc floats Node004 (msg 170..181) once GVAR 390 = 2; Bob's Node019 and Sajag's Node018
            // drop their rat topic (reply fragment and option) then.
            // Breadth-first over the choices (closest options to the target first), each path replayed on a restored copy.
            ScriptTalkView? Guide(string program, string target)
            {
                var code = profile.Program(program) ?? throw new InvalidOperationException($"{program} is not in the RPU profile.");
                var distance = KlamathTalkReport.StaticDistance(code, target);
                int goal = code.Procedures.First(p => p.Name == target).Index;
                var npc = world.Current.Map.AllObjects.First(o => o.Header.Pid >> 24 == 1
                    && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == program));
                byte[] snapshot = CheckpointFile.Encode(world.Capture(catalog.Source.Sha256));
                WorldSession Copy()
                {
                    var copy = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(snapshot), catalog.Source.Sha256, world.InitialMap,
                        runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                    copy.ScriptRandom = (min, _) => min;
                    return copy;
                }
                var queue = new Queue<int[]>();
                queue.Enqueue(Array.Empty<int>());
                for (int tried = 0; queue.Count > 0 && tried < 300; tried++)
                {
                    int[] path = queue.Dequeue();
                    var copy = Copy();
                    var view = copy.BeginScriptTalk(npc.Key, false) ?? throw new InvalidOperationException($"{program} refused to talk.");
                    foreach (int choice in path) view = view.Open ? copy.ChooseScriptTalk(choice) ?? view : view;
                    if (view.Stop == IntDialogueStop.Unsupported) throw new InvalidOperationException($"{program} guided to {target}: {view.Problem}");
                    if (!view.Open || path.Length >= 8) continue;
                    if (view.Stop == IntDialogueStop.AwaitingChoice && Array.IndexOf(view.OptionProcedures, goal) is int at and >= 0)
                    {
                        world = copy;
                        return copy.ChooseScriptTalk(at);
                    }
                    int count = view.Stop == IntDialogueStop.AwaitingChoice ? view.OptionProcedures.Length : 1;
                    foreach (int i in Enumerable.Range(0, count).OrderBy(i => view.Stop == IntDialogueStop.AwaitingChoice
                        ? distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue) : 0))
                        queue.Enqueue(path.Append(i).ToArray());
                }
                return null;
            }
            object Recognition(string label)
            {
                var route = world;
                bool done = Global(questGlobal) == 2;
                object result;
                if (world.CurrentMap == mall)
                {
                    world = Saved($"town talk {label}");
                    world.ScriptRandom = (min, _) => min;
                    var trappers = world.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && !world.IsDefeated(mall, o.Key)
                        && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == KlamathTownsfolk.Trapper)).ToArray();
                    string[] relieved = Enumerable.Range(170, 12).Select(i => profile.Message(114, i)).ToArray();
                    var heard = new List<string>();
                    foreach (var trapper in trappers)
                    {
                        var view = world.BeginScriptTalk(trapper.Key, false) ?? throw new InvalidOperationException($"Trapper {trapper.Key} refused to talk {label}.");
                        string? line = view.Lines.SingleOrDefault(l => l.Length > 0);
                        if (view.Stop != IntDialogueStop.Halted || line == null || relieved.Contains(line) != done || done && line != relieved[0])
                            throw new InvalidOperationException($"Trapper {trapper.Key} {label} floated '{line}' ({view.Stop} {view.Problem}).");
                        heard.Add(line);
                    }
                    if (trappers.Length == 0) throw new InvalidOperationException("No Mall trapper runs kctrapr.int.");
                    result = new { Map = mall, Trappers = trappers.Length, Lines = heard.Distinct().ToArray() };
                }
                else
                {
                    // Both topics follow a paid drink (Bob's Node910, Sajag's Node904/905 take caps): the dude takes the caps of
                    // Downtown's open, unscripted containers first, as the talk report does.
                    world = Saved($"town talk {label}");
                    int caps = 0;
                    foreach (var box in world.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 0 && o.Header.Sid == -1
                        && o.Header.Elevation == world.Location.Elevation && HexNavigation.Valid(o.Header.Tile)
                        && o.Inventory.Any(e => e.Object.Header.Pid == 41)).OrderBy(o => o.Header.Tile).ToArray())
                    {
                        try { Reach($"fund the town talk from {box.Key}", Beside(box.Header.Tile), allowPlacement: false); }
                        catch (InvalidOperationException) { continue; }
                        foreach (var coins in box.Inventory.Where(e => e.Object.Header.Pid == 41).ToArray())
                            if (world.TakeItem(box.Key, coins.Object.Key, coins.Quantity, false) == ItemTakeStatus.Ready) caps += coins.Quantity;
                    }
                    var funded = world;
                    // Slice 28: the bulletin board (ksbboard.int) drops Slim's rat notice (option 160) once GVAR 390 = 2.
                    world = Saved($"bulletin board {label}");
                    var board = world.Current.Map.AllObjects.Single(o => o.Header.Pid >> 24 == 2
                        && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/ksbboard.int"));
                    var notices = world.BeginScriptUse(board.Key, false) ?? throw new InvalidOperationException($"The bulletin board refused its use {label}.");
                    bool ratNotice = notices.Options.Contains(profile.Message(265, 160), StringComparer.Ordinal);
                    if (notices.ReplyMessage != 110 || ratNotice == done)
                        throw new InvalidOperationException($"The bulletin board {label} showed reply {notices.ReplyMessage}, rat notice {ratNotice}.");
                    world.ChooseScriptTalk(notices.Options.Length - 1);
                    var topics = new List<object>();
                    foreach (var (program, node, list, option, fragment) in new[] { (KlamathTownsfolk.Bob, "Node019", 74, 293, 2903), ("scripts/kcsajag.int", "Node018", 81, 292, 2902) })
                    {
                        world = funded;
                        world = Saved($"town talk {label} with {program}");
                        world.ScriptRandom = (min, _) => min;
                        var view = Guide(program, node) ?? throw new InvalidOperationException($"No route reached {program} {node} {label}.");
                        bool offered = view.Options.Contains(profile.Message(list, option), StringComparer.Ordinal);
                        bool told = view.Reply.Contains(profile.Message(list, fragment), StringComparison.Ordinal);
                        if (offered == done || told == done)
                            throw new InvalidOperationException($"{program} {node} {label} offered={offered} told={told} the rats (GVAR 390 = {Global(questGlobal)}).");
                        topics.Add(new { Program = program, Node = node, RatOption = offered, RatFragment = told, Options = view.Options.Length });
                    }
                    result = new { Map = route.CurrentMap, Caps = caps, Topics = topics, BoardRatNotice = ratNotice };
                }
                world = route;
                return result;
            }

            var recognition = new List<object> { Recognition("before the rat quest") };
            var mallEntry = ExitArrival(mall);
            Leg("rat quest Downtown→Mall", TakeExit(mall, allowPlacement: false), mallEntry);
            recognition.Add(Recognition("before the rat quest"));
            // KLA-001 slice 35: the Mall's Highwayman (kscorveg.int), in a fork: its use_p_proc gives the Fuel Cell Regulator
            // (PID 254) and 200 XP once (LVAR 0); a second use, and one after save/load, give nothing.
            object Corvega()
            {
                var route = world;
                world = Saved("the Highwayman fork");
                var car = world.Current.Map.AllObjects.Single(o => o.Header.Pid >> 24 == 2
                    && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kscorveg.int"));
                if (!world.HasScriptedUse(car.Key)) throw new InvalidOperationException("The Highwayman runs no use_p_proc.");
                // The car stands outside Trapper Town's chain-link fence (original render, .local/original_refs/klamall_corvega.png):
                // no hex beside it joins the walkable area from the entry or the Rat Caves ladder corner, even with every door open.
                // Fixture: the dude is placed on a free hex beside it to run the script.
                var nav0 = world.Current.Doors.Navigation(0);
                int[] beside = Beside(car.Header.Tile).Where(nav0.Walkable).ToArray();
                if (beside.Length == 0 || beside.Any(h => nav0.ReachableFrom(world.Location.Hex).Distance(h) >= 0))
                    throw new InvalidOperationException("The Highwayman's surroundings changed: a hex beside it is now reachable or none is free.");
                world.Current.Travel.Arrive(world.Location with { Hex = beside[0] });
                int Regulators() => world.Carried.Where(c => c.Source.Header.Pid == 254).Sum(c => c.Quantity);
                int xp = world.Experience;
                var used = world.BeginScriptUse(car.Key, false) ?? throw new InvalidOperationException("The Highwayman refused its use_p_proc.");
                if (used.Stop != IntDialogueStop.Halted || world.Experience != xp + 200 || Regulators() != 1
                    || !used.Lines.Contains(profile.Message(310, 130), StringComparer.Ordinal))
                    throw new InvalidOperationException($"The Highwayman's use: {used.Stop} {used.Problem} XP+{world.Experience - xp}: {string.Join(" | ", used.Lines)}.");
                world = Saved("the Highwayman's parts taken");
                int after = world.Experience;
                var again = world.BeginScriptUse(car.Key, false)!;
                if (Regulators() != 1 || again.Stop != IntDialogueStop.Halted || world.Experience != after || again.Lines.Any(l => l.Length > 0))
                    throw new InvalidOperationException("The Highwayman gave its parts again after save/load.");
                var result = new { Car = car.Key, car.Header.Tile, Reachable = false, FixtureHex = beside[0], Regulator = 254, Experience = 200, Line = profile.Message(310, 130), Once = true, Restored = true };
                world = route;
                return result;
            }
            object corvega = Corvega();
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

            // KLA-001 slice 27: zclrat's idle walk (map_enter: first timed event in 1..5 s; timed_event_p_proc: a 1..3 hex walk
            // every 3..5 s while no fight is open). A fork, so the scripted route below keeps its native positions.
            object IdleRats(string label)
            {
                var route = world;
                world = Saved($"idle rats before time runs in {label}");
                int map = world.CurrentMap;
                var rats = world.Current.Map.AllObjects.Where(o => (o.Header.Flags & HexNavigation.Hidden) == 0 && !world.IsDefeated(map, o.Key)
                    && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/zclrat.int"))
                    .ToDictionary(o => o.Key, StringComparer.Ordinal);
                var keeng = world.Current.Map.AllObjects.Where(o => o.Header.Pid == bossPid).Select(o => o.Key).ToArray();
                (int Elevation, int Tile) At(string key) { var o = world.EffectiveObject(map, rats[key]); return (o.Header.Elevation, o.Header.Tile); }
                var start = rats.Keys.ToDictionary(k => k, At, StringComparer.Ordinal);
                if (rats.Count == 0 || world.WanderTimers.Count != 0)
                    throw new InvalidOperationException($"The {label} rats had queued timed events before time ran.");
                var random = new SeededCombatRandom(0x5A27);
                int maxFirst = WorldSession.WanderFirstMax * PoisonRules.TicksPerSecond, maxNext = WorldSession.WanderNextMax * PoisonRules.TicksPerSecond;
                world.AdvanceTime(1, random);
                if (!world.WanderTimers.Keys.Order(StringComparer.Ordinal).SequenceEqual(rats.Keys.Order(StringComparer.Ordinal))
                    || world.WanderTimers.Values.Any(t => t < WorldSession.WanderFirstMin * PoisonRules.TicksPerSecond - 1 || t > maxFirst - 1)
                    || keeng.Any(world.WanderTimers.ContainsKey))
                    throw new InvalidOperationException($"map_enter did not queue one 1..5 s timed event per zclrat rodent in {label} (and none for Keeng).");
                var walked = new HashSet<string>(StringComparer.Ordinal);
                for (int second = 0; second < 6; second++)
                {
                    var step = world.AdvanceTime(PoisonRules.TicksPerSecond, random);
                    if (step.Died || world.InCombat) throw new InvalidOperationException($"Idle time in {label} hurt the dude or opened a fight.");
                    walked.UnionWith(step.Wandered);
                }
                var now = rats.Keys.ToDictionary(k => k, At, StringComparer.Ordinal);
                var moved = now.Where(p => p.Value != start[p.Key]).Select(p => p.Key).ToArray();
                if (walked.Count == 0 || walked.Any(k => !rats.ContainsKey(k)) || moved.Length == 0 || moved.Any(k => !walked.Contains(k))
                    || walked.Any(k => now[k].Elevation != start[k].Elevation || FalloutGrid.Distance(now[k].Tile, start[k].Tile) > 2 * WorldSession.WanderStepsMax)
                    || world.WanderTimers.Values.Any(t => t < 1 || t > maxNext))
                    throw new InvalidOperationException($"The {label} rats did not walk 1..3 hexes on their own elevation and requeue 3..5 s.");
                var timers = world.WanderTimers.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
                world = Saved($"idle rats walking in {label}");
                if (!world.WanderTimers.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(timers)
                    || rats.Keys.Any(k => At(k) != now[k]))
                    throw new InvalidOperationException($"Save/load lost the {label} rats' positions or queued timed events.");
                var result = new { Map = map, Rats = rats.Count, Walked = walked.Count, Moved = moved.Length,
                    MaxDistance = moved.Max(k => FalloutGrid.Distance(now[k].Tile, start[k].Tile)),
                    Elevations = moved.Select(k => now[k].Elevation).Distinct().Order().ToArray(), Restored = true };
                world = route;
                return result;
            }

            ResolveRats();
            object mallRats = IdleRats("the Mall");
            Climb(manhole, "rat quest Mall manhole");
            object caveRats = IdleRats("the Rat Caves");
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
            recognition.Add(Recognition("after Keeng Ra'at"));
            var downtownReturn = ExitArrival(downtown);
            Leg("rat quest Mall→Downtown", TakeExit(downtown, allowPlacement: false), downtownReturn);
            world = Saved("returning to Downtown after Keeng Ra'at");
            Completed();
            recognition.Add(Recognition("after Keeng Ra'at"));
            return new { Status = "KEENG_RAAT_QUEST_OK", Offer = offer, Key = boss.Key, OriginalHex = throne, Body = body,
                CombatExperience = combatXp, BossCombatExperience = bossXp, QuestExperience = reward, Karma = 50, Reputation = 5,
                QuestState = Global(questGlobal), Fights = fights, EnteredMall = mallEntry, ReturnedToDowntown = downtownReturn,
                SlimAcknowledged = true, RepeatedReward = false, ContradictorySaveRejected = true, Restored = true, Collapse = collapse,
                IdleRats = new[] { mallRats, caveRats }, Recognition = recognition, Corvega = corvega };
        }

        object CanyonTrial()
        {
            const int canyon = PrologueWorldMap.Canyon, town = PrologueWorldMap.Downtown, robotPid = 0x010000AC, robotSid = 0x04000002;
            const int keycardPid = 305, sightHex = 18670, engineXp = 200;
            int G(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            int RobotLocal() => world.ScriptVariable(IntVariableScope.ScriptLocal, 0, canyon, robotSid);
            int[] Beside(int tile) => Enumerable.Range(0, 6).Select(i => FalloutGrid.Neighbor(tile, i)).OfType<int>().ToArray();
            var before = Saved("Downtown before the Canyon gameplay route");
            int beforeXp = world.Experience, beforeKarma = G(0), beforeRep = G(48);
            var arrival = ExitArrival(canyon);
            Leg("Canyon gameplay Downtown→Canyon", TakeExit(canyon, allowPlacement: false), arrival);
            if (arrival is not { Map: canyon, Elevation: 0, Hex: 20060, Rotation: 3 } || RobotLocal() != 2)
                throw new InvalidOperationException("The Canyon route did not enter on its original grid with the scripted robot armed for sight.");
            var roots = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 0).Objects;
            var robot = roots.Single(o => o.Header.Pid == robotPid && o.Header.Sid == robotSid && o.Header.Tile == 18472
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == robotSid && b.Program.Path == "scripts/kcrob.int"));
            var pilot = roots.Single(o => o.Header.Pid == 0x01000124 && o.Header.Tile == 19701);
            var card = pilot.Inventory.Single(i => i.Object.Header.Pid == keycardPid).Object;
            if (!world.IsCorpse(canyon, pilot.Key) || world.IsDefeated(canyon, pilot.Key) || robot.Inventory.Length != 0
                || world.ContainerContents(pilot.Key).SingleOrDefault(i => i.Source.Key == card.Key) is not { Quantity: 1 })
                throw new InvalidOperationException("The original keycard did not belong to the authored Vertibird corpse before the robot fight.");

            var approach = world.Current.Doors.Navigation(0).FindRoute(world.Location.Hex, sightHex);
            if (approach.Status != RouteStatus.Ready) throw new InvalidOperationException("No walkable approach to the original Canyon robot.");
            var encounter = world.FindEncounter(world.Location);
            var walked = new List<int>();
            foreach (int tile in approach.Tiles.Skip(1))
            {
                if (encounter != null) break;
                world.Current.Travel.MoveTo(tile);
                walked.Add(tile);
                encounter = world.FindEncounter(world.Location);
            }
            if (encounter?.InitiatorKey != robot.Key || walked.Count == 0)
                throw new InvalidOperationException("The original Canyon robot did not start combat when approached on foot.");
            var engagedAt = world.Location;
            var dice = new KlamathTalkReport.FightDice();
            var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
            var actor = fight.Combatants.Single(c => c.Id == robot.Key);
            if (fight.Active != actor || actor.Passive || actor.Team != 80 || actor.Ai?.Number != 145 || actor.HitPoints != 60
                || actor.ActionPointsPerHex != 4 || actor.Immobile || actor.Conditions != DamageFlags.CrippledRightLeg
                || RobotLocal() != 1)
                throw new InvalidOperationException("The Canyon robot did not enter with its original AI, team, injury and hostile local state.");
            int actions = KlamathTalkReport.FightToCompletion(fight, dice, (_, foes) => foes.SingleOrDefault(c => c.Id == robot.Key));
            if (!fight.Turn.Over || fight.Log.OfType<CombatantDied>().SingleOrDefault() is not { KillerId: "player", Experience: engineXp } death
                || death.CombatantId != robot.Key || !fight.Log.OfType<AttackResolved>().Any(a => a.AttackerId == "player" && a.TargetId == robot.Key && a.Damage > 0)
                || world.CommitCombat(fight) != CombatCommitStatus.Ready)
                throw new InvalidOperationException($"The Canyon robot did not die in a native player fight ({actions} actions). "
                    + string.Join(" | ", fight.Log.OfType<AttackResolved>().TakeLast(5)));

            var body = world.Defeated.Single(d => d.Map == canyon && d.Key == robot.Key);
            void VerifyOutcome()
            {
                if (!world.Defeated.Contains(body) || !world.IsCorpse(canyon, robot.Key) || !world.IsCorpse(canyon, pilot.Key) || world.IsDefeated(canyon, pilot.Key)
                    || world.Experience != beforeXp + engineXp || G(0) != beforeKarma || G(48) != beforeRep || G(41) != 1
                    || Enumerable.Range(37, 9).Any(g => g != 41 && G(g) != 0) || RobotLocal() != 1)
                    throw new InvalidOperationException("The Canyon fight lost its corpse, XP, attack local or original karma effects.");
            }
            world = Saved("Canyon robot corpse after combat");
            VerifyOutcome();
            if (world.ContainerContents(robot.Key).Any(i => i.Quantity > 0)) throw new InvalidOperationException("The Canyon robot yielded invented equipment.");
            Reach("Canyon: walk to the original Vertibird crew body", Beside(pilot.Header.Tile), allowPlacement: false);
            if (world.TakeItem(pilot.Key, card.Key, 1, false) != ItemTakeStatus.Ready)
                throw new InvalidOperationException("The original Yellow Reactor Keycard could not be looted from the Canyon crew body.");
            int CarriedCard() => world.Carried.Where(i => i.Source.Key == card.Key && i.Map == canyon).Sum(i => i.Quantity);
            world = Saved("Canyon Yellow Reactor Keycard after looting");
            VerifyOutcome();
            if (CarriedCard() != 1 || world.ContainerContents(pilot.Key).Any(i => i.Quantity > 0))
                throw new InvalidOperationException("Reload changed the original card's source or duplicated its quantity.");
            var returned = ExitArrival(town);
            Leg("Canyon gameplay Canyon→Downtown", TakeExit(town, allowPlacement: false), returned);
            world = Saved("Canyon body and keycard after returning to Downtown");
            VerifyOutcome();
            if (returned is not { Map: town, Elevation: 0, Hex: 17935, Rotation: 2 } || CarriedCard() != 1)
                throw new InvalidOperationException("The return grid or carried Canyon keycard did not survive travel.");

            world = before;
            return new { Status = "KLAMATH_CANYON_OK", Entered = arrival, Robot = robot.Key, EngagedAt = engagedAt, Walked = walked, Team = actor.Team,
                AiPacket = actor.Ai?.Number, Actions = actions, Body = body, Experience = engineXp, KarmaTier = 41,
                Keycard = new { Pid = keycardPid, Body = pilot.Key, Item = card.Key }, Returned = returned, Restored = true };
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
        object? canyonTrial = rpu ? CanyonTrial() : null;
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
        // KLA-001 slice 37: the Mall's back (the region the Rat Caves ladders 16748 and 13478 climb into, 2617 hexes behind the
        // wall line at grid column 82) holds the Nuka-Cola machine: the dude walks to it from the ladder, with no placement.
        object? nukaRoute = null;
        if (!unavailable.Contains(PrologueWorldMap.RatCaves) && world.CurrentMap == PrologueWorldMap.Mall)
        {
            var machine = world.Current.Map.AllObjects.SingleOrDefault(o => o.Header.Pid >> 24 == 2
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/zinuke.int"));
            if (machine != null)
            {
                int from = world.Location.Hex;
                Reach("walk from the Rat Caves ladder to the Nuka-Cola machine", Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(machine.Header.Tile, d)).OfType<int>().ToArray(), allowPlacement: false);
                if (FalloutGrid.Distance(world.Location.Hex, machine.Header.Tile) != 1 || rpu && !world.AcceptsItemUse(machine.Key))
                    throw new InvalidOperationException("The dude did not stand beside the Nuka-Cola machine after the ladder.");
                nukaRoute = new { From = from, Machine = machine.Header.Tile, Beside = world.Location.Hex, UsesItems = world.AcceptsItemUse(machine.Key), Stock = world.NukaStock };
            }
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
            int[] Beside(int tile) => Enumerable.Range(0, 6).Select(i => FalloutGrid.Neighbor(tile, i)).OfType<int>().ToArray();
            ScriptTalkView Choose(ScriptTalkView view, string procedure)
            {
                int index = Array.IndexOf(view.OptionProcedureNames, procedure);
                if (index < 0) throw new InvalidOperationException($"{view.Speaker} did not offer {procedure}: {view.Stop} {view.Problem}; {string.Join(", ", view.OptionProcedureNames)}.");
                return world.ChooseScriptTalk(index) ?? throw new InvalidOperationException($"{view.Speaker}'s dialogue vanished after {procedure}.");
            }
            string[] route = { "Node008", "Node023", "Node024", "Node025" };
            void DiscoverCave(string leg)
            {
                Reach(leg, Beside(ardin.Header.Tile), allowPlacement: false);
                var discovery = world.BeginScriptTalk(ardin.Key, false) ?? throw new InvalidOperationException("Ardin did not open the verified dialogue.");
                foreach (string procedure in route) discovery = Choose(discovery, procedure);
                if (discovery.ReplyMessage != 350 || !discovery.Open)
                    throw new InvalidOperationException($"Ardin did not give the verified Toxic Caves reply: {discovery.Stop} {discovery.Problem}.");
                discovery = Choose(discovery, "Node970");
                if (discovery.Stop == IntDialogueStop.AwaitingMessage) discovery = world.ChooseScriptTalk(0)!;
                if (discovery.Stop != IntDialogueStop.Halted || !CaveKnown() || world.ScriptVariable(IntVariableScope.GameGlobal, 197) != 1
                    || world.ScriptVariable(IntVariableScope.ScriptLocal, 10, downtown, ardin.Header.Sid) != 1)
                    throw new InvalidOperationException($"Ardin's Node025 did not make area 23 known: {discovery.Stop} {discovery.Problem}.");
            }
            DiscoverCave("walk to Ardin");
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

            bool ResolveToxicWalkStep(KlamathTalkReport.FightDice dice, List<ToxicGooEvent> roamingHits, List<object> geckoFights)
            {
                var goo = world.EnterGooHex(dice);
                if (goo.Lethal) throw new InvalidOperationException($"The native walk entered lethal goo at {world.Location.Hex}.");
                roamingHits.AddRange(goo.Events);
                if (world.FindEncounter(world.Location) is not { } encounter) return false;
                var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
                bool Gecko(CombatantState c) => c.Pid is 0x01000050 or 0x01000051 or 0x01000053;
                if (!fight.Combatants.Any(c => c.Id == encounter.InitiatorKey && Gecko(c)))
                    throw new InvalidOperationException($"Unexpected encounter on the Toxic Caves route: {encounter.InitiatorKey}.");
                int actions = KlamathTalkReport.FightToCompletion(fight, dice, (player, foes) => foes.Where(c => !c.Passive && Gecko(c))
                    .OrderBy(c => FalloutGrid.Distance(player.Hex, c.Hex)).FirstOrDefault());
                var defeated = fight.Log.OfType<CombatantDied>().Where(d => d.KillerId == "player").Select(d => d.CombatantId).ToArray();
                if (!fight.Turn.Over || defeated.Length == 0 || world.CommitCombat(fight) != CombatCommitStatus.Ready)
                    throw new InvalidOperationException($"A natural encounter interrupted the Toxic Caves route: {encounter.InitiatorKey}, {actions} actions.");
                geckoFights.Add(new { encounter.InitiatorKey, Actions = actions, Defeated = defeated, GooSteps = fight.Log.OfType<ToxicGooTriggered>().ToArray() });
                return true;
            }

            object ElevatorTrial()
            {
                const int itemSourceMap = 131, electronicPick = 77, lowerSpatial = 15652, upperSpatial = 14080, rubberBoots = 262;
                var fixtureMaps = PrologueWorldMap.CampaignMaps.Append(itemSourceMap).ToArray();
                var mainTrip = world;
                // This RPU container is outside the supported campaign. Stage the acquisition at its original MAP entry.
                world = new WorldSession(Load, fixtureMaps, 3, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(8, 5, 5, 4, 8, 8, 2), new[] { CharacterTrait.HeavyHanded },
                    new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Lockpick, CharacterSkill.Repair }, 25, 0));
                world.SetActiveHand(Hand.Right);
                var spear = world.Carried.Single(i => i.Source.Header.Pid == WorldSession.StartingSpearPid);
                if (world.Wield(spear, Hand.Right, false) != HandStatus.Ready || world.LoadMapFromScript(itemSourceMap).Status != ExitStatus.Ready)
                    throw new InvalidOperationException("Could not stage the elevator fixture at the original Electronic Lockpick map.");
                var toolMap = world.Current.Map.Source;
                var toolEntry = world.Location;
                var locker = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 0).Objects.Single(o => o.Header.Tile == 19289 && o.Header.Pid == 132);
                var pick = locker.Inventory.Single(i => i.Object.Header.Pid == electronicPick).Object;
                Reach("elevator fixture: walk to the Enclave Guard Barracks locker", Beside(locker.Header.Tile), allowPlacement: false);
                if (world.TakeItem(locker.Key, pick.Key, 1, false) != ItemTakeStatus.Ready || world.LoadMapFromScript(downtown).Status != ExitStatus.Ready)
                    throw new InvalidOperationException("Could not acquire the original Electronic Lockpick and stage it at Downtown.");
                CarriedItem CarriedPick() => world.Carried.Single(i => i.Map == itemSourceMap && i.Source.Key == pick.Key && i.Quantity == 1);
                world = Saved("elevator fixture: native Electronic Lockpick carried to Downtown", fixtureMaps);
                CarriedPick();
                DiscoverCave("elevator fixture: discover Toxic Caves from Ardin");
                if (TakeExit(PrologueWorldMap.Mall, allowPlacement: false).Status != ExitStatus.Ready || world.CurrentMap != PrologueWorldMap.Mall)
                    throw new InvalidOperationException("Could not use the native Mall exit for the elevator route's Rubber Boots.");
                var bootLocker = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 0).Objects.Single(o => o.Header.Tile == 15283
                    && o.Header.Pid == 189 && o.Inventory.Any(i => i.Object.Header.Pid == rubberBoots));
                var boots = bootLocker.Inventory.Single(i => i.Object.Header.Pid == rubberBoots).Object;
                Reach("elevator route: walk to the Mall Rubber Boots locker", Beside(bootLocker.Header.Tile), allowPlacement: false);
                if (world.TakeItem(bootLocker.Key, boots.Key, 1, false) != ItemTakeStatus.Ready
                    || TakeExit(downtown, allowPlacement: false).Status != ExitStatus.Ready || world.CurrentMap != downtown)
                    throw new InvalidOperationException("Could not take the Mall's original Rubber Boots and return through the Downtown exit.");
                Open(TempleTravel.WorldMapDestination, PrologueWorldMap.Klamath);
                March(caveCenter);
                var entered = Enter(caveArea, caveMap);

                var dice = new KlamathTalkReport.FightDice();
                var roamingHits = new List<ToxicGooEvent>();
                var geckoFights = new List<object>();
                bool Walked() => ResolveToxicWalkStep(dice, roamingHits, geckoFights);
                void Walk(string leg, int[] targets) => Reach(leg, targets, allowPlacement: false, onStep: Walked);
                const int stairs = 20879;
                if (TakeLadder(stairs, allowPlacement: false, onStep: Walked).Status != ExitStatus.Ready
                    || world.Location is not { Map: caveMap, Elevation: 1, Hex: 15348 })
                    throw new InvalidOperationException("Could not descend the original Toxic Caves stairs with the Electronic Lockpick.");
                var generator = world.ToxicGenerator ?? throw new InvalidOperationException("The original Toxic Caves generator was not bound.");
                var gate = world.ToxicElevatorDoor ?? throw new InvalidOperationException("The original Toxic Caves elevator door was not bound.");
                var basementDoor = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 2).Objects.Single(o => o.Header.Tile == 14280 && o.Header.Pid == gate.Header.Pid);
                DoorState Door(string key) => world.Current.Doors.Get(key) ?? throw new InvalidOperationException($"Missing elevator door state for {key}.");
                int Power() => world.ScriptVariable(IntVariableScope.GameGlobal, 601);
                int GateLocal(int index) => world.ScriptVariable(IntVariableScope.ScriptLocal, index, caveMap, gate.Header.Sid);
                CombatTests.Scripted Roll(bool hit) => CriticalRules.CriticalsAllowed(world.GameTime)
                    ? new(hit ? 1 : 100, 100) : new(hit ? 1 : 100);

                Walk("elevator: approach the unpowered gate", Beside(gate.Header.Tile));
                if (world.ToxicElevatorPowered || Power() != 0 || !Door(gate.Key).IsLocked || GateLocal(0) != 0 || GateLocal(5) != 0 || world.ToxicElevatorStops.Count != 0
                    || world.UseToxicElevator(2, false).Status != ExitStatus.NoExit
                    || world.Current.Doors.Toggle(gate.Key, world.Location.Hex, 1, false) != DoorUseStatus.Unpowered
                    || world.UseToxicLockpick(gate.Key, false) is not { Status: DoorUseStatus.Unpowered, MessageId: 501 }
                    || world.UseToxicTool(gate.Key, CarriedPick(), false, new CombatTests.Scripted()) is not { Status: DoorUseStatus.Unpowered, MessageId: 501 })
                    throw new InvalidOperationException("The unpowered gate accepted use or the elevator left from outside its spatial.");

                var checkpoint = world.Capture(catalog.Source.Sha256);
                var legacy = checkpoint with
                {
                    Areas = checkpoint.Areas.Select(area => area.Map != caveMap ? area : area with
                    {
                        Session = area.Session with { Doors = area.Session.Doors.Select(row => row.Key != gate.Key ? row
                            : row with { Flags = gate.Header.Flags, OpenFlags = gate.State["openFlags"] }).ToArray() }
                    }).ToArray()
                };
                if (legacy.Version != 14 || legacy.ToxicElevator != null)
                    throw new InvalidOperationException("The unpowered elevator fixture did not match the old v14 save shape.");
                world = WorldSession.Restore(Load, fixtureMaps, CheckpointFile.Decode(CheckpointFile.Encode(legacy)), catalog.Source.Sha256,
                    world.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                saves++;
                if (!Door(gate.Key).IsLocked || Door(gate.Key).IsOpen || Power() != 0 || world.Location != legacy.Areas.Single(a => a.Map == caveMap).Location)
                    throw new InvalidOperationException("The unchanged pre-elevator v14 gate did not load as closed, locked and unpowered.");

                Walk("elevator: approach the generator beside Smiley", Beside(generator.Header.Tile));
                int repairXp = world.Experience;
                var repairFailed = world.UseSkillOn(CharacterSkill.Repair, generator.Key, false, Roll(false));
                if (repairFailed is not { Status: PrologueSkillUseStatus.Ready, MessageId: 401, Check: { Modifier: -40, Outcome: SkillRollOutcome.Failure } }
                    || world.ToxicElevatorPowered || Power() != 0 || world.Experience != repairXp)
                    throw new InvalidOperationException("Failed Repair did not leave the Toxic Caves generator down.");
                var repair = world.UseSkillOn(CharacterSkill.Repair, generator.Key, false, Roll(true));
                if (repair is not { Status: PrologueSkillUseStatus.Ready, MessageId: 400, Check: { Modifier: -40, Outcome: SkillRollOutcome.Success } }
                    || !world.ToxicElevatorPowered || Power() != 1 || world.Experience != repairXp)
                    throw new InvalidOperationException("Successful Repair did not power the Toxic Caves generator without a reward.");
                world = Saved("Toxic Caves generator powered, gate still locked", fixtureMaps);
                if (!world.ToxicElevatorPowered || Power() != 1 || !Door(gate.Key).IsLocked)
                    throw new InvalidOperationException("Save/load changed generator power or unlocked the gate without a tool.");

                Walk("elevator: return to the powered gate", Beside(gate.Header.Tile));
                int lockXp = world.Experience;
                if (world.UseToxicLockpick(gate.Key, false) is not { Status: DoorUseStatus.ElectronicLock, MessageId: 503 }
                    || world.UseToxicTool(gate.Key, CarriedPick(), false, Roll(false)) is not
                        { Status: DoorUseStatus.Ready, MessageId: 172, Outcome: SkillRollOutcome.Failure, Experience: 0 }
                    || !Door(gate.Key).IsLocked || world.Experience != lockXp)
                    throw new InvalidOperationException("The powered gate ignored its electronic lock or consumed XP on a failure.");
                var picked = world.UseToxicTool(gate.Key, CarriedPick(), false, Roll(true));
                if (picked is not { Status: DoorUseStatus.Ready, MessageId: 170, Outcome: SkillRollOutcome.Success, Experience: 85 }
                    || Door(gate.Key).IsLocked || GateLocal(0) != 1 || GateLocal(5) != 1 || world.Experience != lockXp + 85)
                    throw new InvalidOperationException("The original Electronic Lockpick did not unlock the gate and award 85 XP.");

                ActorLocation down = new(caveMap, 2, 14480, 2), up = new(caveMap, 1, 16052, 2);
                ActorLocation Ride(int spatial, int floor, ActorLocation destination, string doorKey)
                {
                    if (world.Current.Doors.Toggle(doorKey, world.Location.Hex, world.Location.Elevation, false) != DoorUseStatus.Ready
                        || !Door(doorKey).IsOpen)
                        throw new InvalidOperationException($"The walk to elevator floor {floor} could not open its originating door.");
                    Walk($"elevator: enter the native spatial {spatial}", new[] { spatial });
                    var stops = world.ToxicElevatorStops.ToArray();
                    if (stops.Length != 2 || stops[0] != new ToxicElevatorStop(1, up) || stops[1] != new ToxicElevatorStop(2, down)
                        || world.UseToxicElevator(floor, true).Status != ExitStatus.Busy || world.UseToxicElevator(3, false).Status != ExitStatus.NoExit
                        || world.UseToxicElevator(floor, false) is not { Status: ExitStatus.Ready, Destination: { } arrival }
                        || destination != arrival || world.Location != destination || Door(doorKey).IsOpen || world.ToxicElevatorStops.Count != 0)
                        throw new InvalidOperationException($"The original elevator spatial did not reach floor {floor} and close its departing door.");
                    return arrival;
                }
                var descended = Ride(lowerSpatial, 2, down, gate.Key);
                world = Saved("Toxic Caves elevator arrived in level 2", fixtureMaps);
                if (world.Location != down || !world.ToxicElevatorPowered || Power() != 1 || Door(gate.Key).IsLocked || Door(gate.Key).IsOpen
                    || world.Experience != lockXp + 85)
                    throw new InvalidOperationException("Save/load on elevator level 2 changed the trip, power, lock or XP.");

                // KLA-001 slice 31: the basement cabinet's original RadAway and Rad-X (19287/e2), taken in the sentry fight in a fork.
                object FightDrugs()
                {
                    var route = world;
                    world = Saved("radiation drugs before the sentry fight", fixtureMaps);
                    var cabinet = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 2).Objects.Single(o => o.Header.Tile == 19287
                        && o.Inventory.Any(i => i.Object.Header.Pid == RadiationDrugProfile.RadAwayPid) && o.Inventory.Any(i => i.Object.Header.Pid == RadiationDrugProfile.RadXPid));
                    Reach("radiation drugs: walk to the basement cabinet", Beside(cabinet.Header.Tile), allowPlacement: false);
                    foreach (int pid in new[] { RadiationDrugProfile.RadAwayPid, RadiationDrugProfile.RadXPid })
                        if (world.TakeItem(cabinet.Key, cabinet.Inventory.First(i => i.Object.Header.Pid == pid).Object.Key, 1, false) != ItemTakeStatus.Ready)
                            throw new InvalidOperationException($"The basement cabinet did not yield its original PID {pid}.");
                    int Units(int pid) => world.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity);
                    var bot = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 2).Objects.Single(o => o.Header.Pid == 0x0100004E && o.Header.Tile == 15073);
                    var path = Beside(bot.Header.Tile).Select(hex => world.Current.Doors.Navigation(2).FindRoute(world.Location.Hex, hex))
                        .Where(rt => rt.Status == RouteStatus.Ready).OrderBy(rt => rt.Tiles.Length).First();
                    var spotted = world.FindEncounter(world.Location);
                    foreach (int tile in path.Tiles.Skip(1)) { if (spotted != null) break; world.Current.Travel.MoveTo(tile); spotted = world.FindEncounter(world.Location); }
                    if (spotted?.InitiatorKey != bot.Key) throw new InvalidOperationException("The sentry did not spot the dude in the drug fork.");
                    var drugDice = new KlamathTalkReport.FightDice();
                    var rolls = new AddictionRoll(drugDice);
                    int rads = world.Radiation, resistance = world.Sheet.RadiationResistance;
                    world.TakeRadiationLines();
                    var fight = world.BeginCombat(spotted, world.PlayerWeapon(), rolls);
                    for (int guard = 0; guard < 4 && fight.Active?.IsPlayer == false; guard++) CombatAi.TakeTurn(fight);
                    if (fight.Get("player") is not { RadAwayDoses: 1, RadXDoses: 1 }) throw new InvalidOperationException("The fight did not see the carried radiation drugs.");
                    fight.Execute(CombatActionProposal.OpenInventory("player"));
                    var radX = fight.Execute(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadXPid));
                    rolls.Next = 5;
                    var radAway = fight.Execute(CombatActionProposal.UseRadiationDrug("player", RadiationDrugProfile.RadAwayPid));
                    var used = radAway.Events.OfType<RadiationDrugUsed>().SingleOrDefault();
                    if (radX.Status != CombatActionStatus.Ready || used is not { AddictionRoll: 5 } || fight.PlayerRadiationResistanceBonus != 50)
                        throw new InvalidOperationException($"The radiation drugs were refused in the fight: {radX.Status} {radAway.Status} {used}.");
                    KlamathTalkReport.FightToCompletion(fight, drugDice, (_, foes) => foes.SingleOrDefault(c => c.Id == bot.Key));
                    if (!fight.Turn.Over || world.CommitCombat(fight) != CombatCommitStatus.Ready)
                        throw new InvalidOperationException("The sentry fight with radiation drugs did not settle.");
                    var lines = world.TakeRadiationLines();
                    int dosed = Math.Min(95, resistance + 50);
                    if (Units(RadiationDrugProfile.RadAwayPid) != 0 || Units(RadiationDrugProfile.RadXPid) != 0 || world.RadiationResistanceDrugBonus != 50
                        || world.Sheet.RadiationResistance != dosed || world.Radiation != Math.Max(0, rads - 25) || !world.RadAwayAddicted
                        || world.RadAwayWithdrawal is not { Start: true } || world.DrugEvents.Count(e => e.Pid is RadiationDrugProfile.RadAwayPid or RadiationDrugProfile.RadXPid) != 4
                        || !lines.Contains(DrugLine(dosed - resistance, RadiationRules.ResistanceStat), StringComparer.Ordinal))
                        throw new InvalidOperationException($"The fight's radiation drugs did not reach the world: {world.Sheet.RadiationResistance}% {world.Radiation} rads, "
                            + $"addicted {world.RadAwayAddicted}; {string.Join(" | ", lines)}.");
                    world = Saved("radiation drugs settled after the sentry fight", fixtureMaps);
                    if (world.Sheet.RadiationResistance != dosed || !world.RadAwayAddicted) throw new InvalidOperationException("Save/load lost the fight's radiation drugs.");
                    var result = new { Cabinet = cabinet.Key, Resistance = new[] { resistance, dosed }, Radiation = new[] { rads, world.Radiation },
                        AddictionRoll = used.AddictionRoll, Addicted = true, Restored = true };
                    world = route;
                    return result;
                }
                object fightDrugs = FightDrugs();

                const int sentryPid = 0x0100004E, sentrySid = 0x04000010, rocketLauncher = 270, reserveAmmo = 274, sentryAward = 600;
                var basement = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 2);
                var sentry = basement.Objects.Single(o => o.Header.Pid == sentryPid && o.Header.Sid == sentrySid && o.Header.Tile == 15073
                    && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kcwupass.int"));
                var approach = Beside(sentry.Header.Tile).Select(hex => world.Current.Doors.Navigation(2).FindRoute(world.Location.Hex, hex))
                    .Where(r => r.Status == RouteStatus.Ready).OrderBy(r => r.Tiles.Length).First();
                var encounter = world.FindEncounter(world.Location);
                foreach (int tile in approach.Tiles.Skip(1))
                {
                    if (encounter != null) break;
                    world.Current.Travel.MoveTo(tile);
                    encounter = world.FindEncounter(world.Location);
                }
                if (encounter?.InitiatorKey != sentry.Key)
                    throw new InvalidOperationException("The native basement sentry did not spot the player along the original route.");
                var engagedAt = world.Location;
                var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
                var bot = fight.Combatants.Single(c => c.Id == sentry.Key);
                var launcher = bot.Weapon;
                if (!ReferenceEquals(fight.Active, bot) || bot.Passive || bot.HitPoints != 120 || bot.Team != 154 || bot.Ai?.Number != 32
                    || launcher is not { Pid: rocketLauncher, DamageType: DamageType.Explosion, MinDamage: 10, MaxDamage: 30, Range: 30, ActionPoints: 3, Rounds: 6, AmmoPid: 14 }
                    || bot.Ammunition.Where(a => a.Data.Pid == reserveAmmo).Sum(a => a.Rounds) != 18)
                    throw new InvalidOperationException("The native basement sentry did not start hostile with its RPU launcher, health and ammunition.");

                int startingDamage = world.MaxHitPoints - world.HitPoints;
                var botTurn = dice.AiTurnWithHit(fight);
                var rocketHit = botTurn.OfType<AttackResolved>().FirstOrDefault(a => a.AttackerId == bot.Id && a.TargetId == "player" && a.Hit);
                var spent = botTurn.OfType<AmmoSpent>().FirstOrDefault(a => a.CombatantId == bot.Id);
                if (rocketHit is not { DamageRoll: 30, Damage: 30, ActionPointsSpent: 3 } || spent is not { Rounds: 1, Left: 5 })
                    throw new InvalidOperationException("The sentry's first turn did not use the native explosive shot against the player. "
                        + string.Join<CombatEvent>(" | ", botTurn));
                // The rocket bursts too (attackCompute): its misses fly on to the cave wall beside the dude and their blasts would
                // finish him at 3 HP. He is kept standing so the fight can show the sentry's corpse and XP.
                if (botTurn.OfType<WeaponExploded>().FirstOrDefault(b => b.AttackerId == bot.Id) is not { Radius: 3, CenterHex: var firstBlast } || firstBlast != engagedAt.Hex && firstBlast != fight.Get("player").Hex)
                    throw new InvalidOperationException("The sentry's rocket did not burst on the player.");
                fight.Cheats = new CombatCheats(PlayerInvulnerable: true);
                int sentryXp = world.Experience;
                int actions = KlamathTalkReport.FightToCompletion(fight, dice, (_, foes) => foes.SingleOrDefault(c => c.Id == sentry.Key));
                int sentryBlasts = fight.Log.OfType<WeaponExploded>().Count(b => b.AttackerId == bot.Id);
                var death = fight.Log.OfType<CombatantDied>().SingleOrDefault(d => d.CombatantId == sentry.Key);
                if (!fight.Turn.Over || death is not { KillerId: "player", Experience: sentryAward }
                    || world.CommitCombat(fight) != CombatCommitStatus.Ready || world.Experience != sentryXp + sentryAward
                    || world.MaxHitPoints - world.HitPoints != startingDamage + rocketHit.Damage)
                    throw new InvalidOperationException($"The native sentry fight did not apply the rocket hit, corpse and {sentryAward} XP ({actions} actions). "
                        + string.Join(" | ", fight.Log.OfType<AttackResolved>().TakeLast(4)) + " || "
                        + string.Join<CombatEvent>(" | ", fight.Log.Where(e => e is WeaponExploded or CombatantDied or StrayHit or CombatantMoved)));

                var body = world.Defeated.Single(d => d.Map == caveMap && d.Key == sentry.Key);
                var launcherItem = sentry.Inventory.Single(i => i.Object.Header.Pid == rocketLauncher).Object;
                var finalLoad = world.WeaponLoad(caveMap, launcherItem);
                if (finalLoad == (launcher.AmmoPid, launcher.Rounds)) throw new InvalidOperationException("The sentry's original launcher did not persist its spent ammunition.");
                void SentryRemains()
                {
                    if (!world.Defeated.Contains(body) || world.ContainerContents(sentry.Key).Any(i => i.Quantity > 0)
                        || sentry.Inventory.Any(i => world.CanTakeItem(sentry.Key, i.Object.Key, 1, false) != ItemTakeStatus.Unavailable)
                        || world.Experience != sentryXp + sentryAward || world.WeaponLoad(caveMap, launcherItem) != finalLoad)
                        throw new InvalidOperationException("The sentry corpse, restricted arms or combat award changed.");
                }
                SentryRemains();
                world = Saved("Toxic Caves sentry corpse after genuine combat", fixtureMaps);
                SentryRemains();

                var armory = basement.Objects.Single(o => o.Header.Tile == 21671 && o.Header.Pid == 189);
                var equipment = armory.Inventory.Where(i => i.Object.Header.Pid is 381 or 350).ToArray();
                if (equipment.Length != 2) throw new InvalidOperationException("The RPU basement armory did not contain its original gear.");
                Walk("elevator: walk to the original basement armory", Beside(armory.Header.Tile));
                foreach (var item in equipment)
                    if (world.TakeItem(armory.Key, item.Object.Key, 1, false) != ItemTakeStatus.Ready)
                        throw new InvalidOperationException($"The original basement armory gear PID {item.Object.Header.Pid} could not be taken.");
                world = Saved("Toxic Caves basement armory looted", fixtureMaps);
                void ArmoryLoot()
                {
                    if (equipment.Any(i => !world.Carried.Any(c => c.Source.Key == i.Object.Key && c.Map == caveMap && c.Quantity == 1)))
                        throw new InvalidOperationException("The basement armory loot did not survive travel or save/load.");
                }
                ArmoryLoot();
                SentryRemains();
                if (world.ContainerContents(armory.Key).Any(i => i.Quantity > 0 && equipment.Any(e => e.Object.Key == i.Key)))
                    throw new InvalidOperationException("Reload returned the native armory's looted gear to its original container.");
                var sentryResult = new { Status = "TOXIC_SENTRY_OK", Key = sentry.Key, EngagedAt = engagedAt, Team = bot.Team, AiPacket = bot.Ai?.Number,
                    RocketHit = rocketHit, InitialAmmo = launcher.Rounds, Spent = spent, FinalLoad = new { finalLoad.AmmoPid, finalLoad.Rounds },
                    Reloaded = fight.Log.OfType<WeaponReloaded>().Where(a => a.CombatantId == bot.Id).ToArray(), Actions = actions, RocketBlasts = sentryBlasts,
                    Experience = sentryAward, Body = body, CorpseEquipmentUnavailable = true, Armory = armory.Key,
                    Loot = equipment.Select(i => new { i.Object.Key, i.Object.Header.Pid }).ToArray(), Restored = true };

                Walk("elevator: approach the basement door for return", Beside(basementDoor.Header.Tile));
                var ascended = Ride(upperSpatial, 1, up, basementDoor.Key);
                Walk("elevator: return to the unlocked gate", Beside(gate.Header.Tile));
                if (world.UseToxicTool(gate.Key, CarriedPick(), false, Roll(true)) is not { Status: DoorUseStatus.Ready, MessageId: 189, Experience: 0 }
                    || !Door(gate.Key).IsLocked
                    || world.UseToxicTool(gate.Key, CarriedPick(), false, Roll(true)) is not { Status: DoorUseStatus.Ready, MessageId: 170, Experience: 0 }
                    || Door(gate.Key).IsLocked || world.Experience != sentryXp + sentryAward)
                    throw new InvalidOperationException("Relocking the Toxic Caves gate repeated its XP or failed to preserve the electronic lock.");
                world = Saved("Toxic Caves elevator returned and reran the electronic lock", fixtureMaps);
                if (world.Experience != sentryXp + sentryAward || Power() != 1 || Door(gate.Key).IsLocked || Door(basementDoor.Key).IsOpen)
                    throw new InvalidOperationException("The return checkpoint lost generator power, the result of the elevator trip or the XP guard.");
                SentryRemains();
                ArmoryLoot();
                CarriedPick();
                if (!world.Carried.Any(i => i.Source.Key == boots.Key && i.Quantity == 1))
                    throw new InvalidOperationException("The Rubber Boots from the Mall did not survive the elevator trip.");
                world = mainTrip;
                return new { Status = "TOXIC_ELEVATOR_OK", FightRadiationDrugs = fightDrugs, ItemSource = new { Map = toolMap, Entry = toolEntry, Locker = locker.Key, Item = pick.Key,
                    Pid = electronicPick, StagedOutsideCampaign = true }, BootsSource = new { Locker = bootLocker.Key, Boots = boots.Key }, CaveEntry = entered,
                    Generator = generator.Key, Gate = gate.Key, Repair = repair.Check, Descended = descended, Ascended = ascended,
                    LockExperience = picked.Experience, GeckoFights = geckoFights, GooSteps = roamingHits, LegacyV14Restored = true,
                    Sentry = sentryResult, Restored = true };
            }

            object GooTrial()
            {
                const int boots = 262, totalGlobal = 132, dayGlobal = 133, mutationGlobal = 193;
                const int westDry = 19907, westWet = 19708, eastDry = 22705, eastWet = 22505;
                var dice = new KlamathTalkReport.FightDice();
                int G(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
                (int Total, int Day, int Mutation) Globals() => (G(totalGlobal), G(dayGlobal), G(mutationGlobal));
                int Boots() => world.Carried.Where(i => i.Source.Header.Pid == boots).Sum(i => i.Quantity);
                var spatials = world.ToxicGooSpatials.ToArray();
                int SidAt(int hex) => spatials.Single(s => s.Elevation == 0 && FalloutGrid.Distance(hex, s.Tile) <= s.Radius).Sid;
                if (spatials.Length != 27 || spatials.Count(s => s.Elevation == 0) != 3 || Boots() != 0 || Globals() != (0, 0, 0))
                    throw new InvalidOperationException("The Toxic Caves did not start with the native RPU goo geometry and an unprotected player.");
                int westSid = SidAt(westWet), eastSid = SidAt(eastWet);

                var roamingHits = new List<ToxicGooEvent>();
                var geckoFights = new List<object>();
                bool Walked() => ResolveToxicWalkStep(dice, roamingHits, geckoFights);
                ToxicGooResult Step(int tile, ICombatRandom random)
                {
                    if (FalloutGrid.Distance(world.Location.Hex, tile) != 1 || !world.Current.Doors.Navigation(world.Location.Elevation).Walkable(tile))
                        throw new InvalidOperationException($"Goo test step {world.Location.Hex}→{tile} is not an adjacent walkable hex.");
                    world.Current.Travel.MoveTo(tile);
                    return world.EnterGooHex(random);
                }
                void DryStep(int tile)
                {
                    var empty = Step(tile, new CombatTests.Scripted());
                    if (empty.Lethal || empty.Events.Any()) throw new InvalidOperationException($"Hex {tile} was not dry.");
                }
                ToxicGooEvent WetStep(int tile, int sid, ICombatRandom random, int damage, bool broke = false)
                {
                    int hp = world.HitPoints, radiation = world.Radiation, beforeBoots = Boots();
                    var result = Step(tile, random);
                    if (result.Lethal || result.Events is not [{ } contact] || contact.Sid != sid || contact.Damage != damage
                        || contact.BootsLost != broke || world.HitPoints != hp - damage || world.Radiation != radiation
                        || Boots() != beforeBoots - (broke ? 1 : 0))
                        throw new InvalidOperationException($"Goo contact {tile} did not apply the expected {damage} plasma HP and boot wear={broke}.");
                    return contact;
                }

                var beforeGoo = Saved("Toxic Caves before the independent goo and boots routes");
                Reach("walk to the dry edge of the western goo", new[] { westDry }, allowPlacement: false, onStep: () =>
                {
                    var goo = world.EnterGooHex(dice);
                    if (goo.Events.Length != 0 || goo.Lethal) throw new InvalidOperationException($"The dry approach entered goo at {world.Location.Hex}.");
                    return false;
                });

                var beforeCombatStep = Saved("before a walk into goo during manual combat");
                var manual = world.FindManualEncounter(world.Location) ?? throw new InvalidOperationException("No verified cave foes remained for manual combat.");
                int combatHp = world.HitPoints;
                var gooFight = world.BeginCombat(manual, world.PlayerWeapon(), dice);
                var move = gooFight.Execute(CombatActionProposal.Move("player", westWet));
                if (move.Status != CombatActionStatus.Ready || move.Events.OfType<ToxicGooTriggered>().ToArray() is not
                    [{ CombatantId: "player", Exposure: { Damage: 2, MessageId: 110 } }] || gooFight.Get("player").HitPoints != combatHp - 2
                    || gooFight.Preview(CombatActionProposal.UndoMove("player")).Status == CombatActionStatus.Ready || Globals() != (0, 0, 0))
                    throw new InvalidOperationException("The combat step did not apply and stage one verified goo contact.");
                world.AbandonCombat();
                if (world.HitPoints != combatHp || Globals() != (0, 0, 0))
                    throw new InvalidOperationException("Abandoning the fight committed the staged goo exposure.");
                world = beforeCombatStep;

                if (world.GameTime < CriticalRules.TicksPerDay)
                    world.AdvanceTime((int)(CriticalRules.TicksPerDay - world.GameTime));
                int exposureDay = (int)(world.GameTime / CriticalRules.TicksPerDay), beforeHp = world.HitPoints;
                var messages = new List<int?>();
                for (int step = 1; step <= 16; step++)
                {
                    messages.Add(WetStep(westWet, westSid, new CombatTests.Scripted(), 2).MessageId);
                    int? expectedMessage = step > 15 ? null : step == 15 ? 150 : step >= 8 ? 140 : 110;
                    var expected = (Math.Min(step * 2, 30), step < 15 ? 0 : exposureDay, step < 15 ? 0 : 1);
                    if (Globals() != expected || messages[^1] != expectedMessage)
                        throw new InvalidOperationException($"Unexpected G132/G133/G193 after goo contact {step}: {Globals()}, expected {expected}.");
                    DryStep(westDry);
                    if (step is 8 or 15)
                    {
                        int hp = world.HitPoints;
                        world = Saved($"goo mutation progress after {step} contacts");
                        if (Globals() != expected || world.HitPoints != hp)
                            throw new InvalidOperationException("Save/load changed toxic goo damage or mutation progress.");
                    }
                }
                var unprotected = new { Steps = messages.Count, Damage = beforeHp - world.HitPoints,
                    G132 = G(totalGlobal), G133 = G(dayGlobal), G193 = G(mutationGlobal), Messages = messages };

                world = beforeGoo;
                var locker = world.Current.Map.ObjectLayers.Single(l => l.Elevation == 0).Objects.Single(o => o.Header.Tile == 23712
                    && o.Header.Pid == 188 && o.Inventory.Any(i => i.Object.Header.Pid == boots));
                var pair = locker.Inventory.Single(i => i.Object.Header.Pid == boots).Object;
                Reach("walk to the original Rubber Boots locker", Beside(locker.Header.Tile), allowPlacement: false, onStep: Walked);
                if (roamingHits.Count == 0 || geckoFights.Count == 0 || world.TakeItem(locker.Key, pair.Key, 1, false) != ItemTakeStatus.Ready || Boots() != 1)
                    throw new InvalidOperationException($"The native Rubber Boots pickup did not follow a walk through goo with real gecko combat at {world.Location}.");
                world = Saved("carrying the original Rubber Boots");
                if (Boots() != 1) throw new InvalidOperationException("The original Rubber Boots did not survive save/load.");
                // KLA-001 slice 29: the locker's original Rad-X (PID 109), taken and used in a fork of the route.
                object RadX()
                {
                    var route = world;
                    world = Saved("Rad-X fork at the boots locker");
                    var native = locker.Inventory.Single(i => i.Object.Header.Pid == RadiationDrugProfile.RadXPid).Object;
                    if (world.TakeItem(locker.Key, native.Key, 1, false) != ItemTakeStatus.Ready)
                        throw new InvalidOperationException("The boots locker did not yield its original Rad-X.");
                    var pill = world.Carried.Single(c => c.Source.Key == native.Key);
                    int baseline = world.Sheet.RadiationResistance;
                    world.TakeRadiationLines();
                    if (world.CanUseDrug(pill, false) != DrugUseStatus.Ready || world.UseDrug(pill, new SeededCombatRandom(29), false).Status != DrugUseStatus.Ready)
                        throw new InvalidOperationException("The original Rad-X could not be taken.");
                    int dosed = Math.Min(95, baseline + 50);
                    var taken = world.TakeRadiationLines();
                    if (world.Sheet.RadiationResistance != dosed || world.RadiationResistanceDrugBonus != 50 || world.Carried.Any(c => c.Source.Key == native.Key)
                        || !taken.SequenceEqual(new[] { DrugLine(dosed - baseline, RadiationRules.ResistanceStat) }))
                        throw new InvalidOperationException($"Rad-X gave {world.Sheet.RadiationResistance}% from {baseline}%: {string.Join(" | ", taken)}.");
                    world = Saved("Rad-X acting");
                    if (world.Sheet.RadiationResistance != dosed || world.DrugEvents.Count(e => e.Pid == RadiationDrugProfile.RadXPid) != 2)
                        throw new InvalidOperationException("Save/load lost Rad-X's bonus or its reversals.");
                    var stages = new List<int> { world.Sheet.RadiationResistance };
                    foreach (int bonus in new[] { 25, 0 })
                    {
                        int before = world.Sheet.RadiationResistance;
                        world.AdvanceTime(1440 * 600);
                        int after = world.Sheet.RadiationResistance;
                        var lines = world.TakeRadiationLines().Where(l => l.Contains(profile.GameMessage("stat", 131)!, StringComparison.Ordinal)).ToArray();
                        if (world.RadiationResistanceDrugBonus != bonus || after != Math.Min(95, baseline + bonus)
                            || !lines.SequenceEqual(after == before ? Array.Empty<string>() : new[] { DrugLine(after - before, RadiationRules.ResistanceStat) }))
                            throw new InvalidOperationException($"Rad-X's reversal left {after}% (bonus {world.RadiationResistanceDrugBonus}).");
                        world = Saved($"Rad-X bonus {bonus}");
                        if (world.Sheet.RadiationResistance != after) throw new InvalidOperationException("Save/load changed Rad-X's remaining bonus.");
                        stages.Add(after);
                    }
                    var result = new { Item = native.Key, Baseline = baseline, Stages = stages, Line = taken.Single(), Restored = true };
                    world = route;
                    return result;
                }
                object radX = RadX();
                Reach("walk from the locker to the eastern goo edge", new[] { eastDry }, allowPlacement: false, onStep: Walked);
                var protectedGlobals = Globals();
                var protectedStep = WetStep(eastWet, eastSid, new CombatTests.Scripted(100), 0);
                DryStep(eastDry);
                var wear = WetStep(eastWet, eastSid, new CombatTests.Scripted(1), 0, broke: true);
                if (wear.MessageId != 130 || Globals() != protectedGlobals)
                    throw new InvalidOperationException("The protective steps advanced mutation or did not present the Rubber Boots wear message.");
                world = Saved("the boots destroyed by toxic goo");
                if (Boots() != 0 || Globals() != protectedGlobals || world.ContainerContents(locker.Key).Any(i => i.Source.Key == pair.Key && i.Quantity > 0))
                    throw new InvalidOperationException("The worn-out Rubber Boots returned to the pack or the original locker after save/load.");
                DryStep(eastDry);
                var afterWear = WetStep(eastWet, eastSid, new CombatTests.Scripted(), 2);
                return new { Status = "TOXIC_GOO_OK", Spatials = spatials.Length, Unprotected = unprotected, RadX = radX,
                    Locker = locker.Key, Boots = pair.Key, GeckoFights = geckoFights, ApproachGoo = roamingHits,
                    Protected = protectedStep, Worn = wear, AfterWear = afterWear, CombatStepChecked = true, Restored = true };
            }

            var beforeGooTrial = Saved("the Toxic Caves before the goo trial");
            var gooTrial = GooTrial();
            world = beforeGooTrial;
            var elevatorTrial = ElevatorTrial();
            object GeckoHunt(string stage, int[] markers, bool skinning, bool? radioactiveBite = null)
            {
                const int little = 0x01000050, tough = 0x01000051, golden = 0x01000053;
                const string gecko = "scripts/zcgecko.int", lessGecko = "scripts/zclgecko.int";
                int map = world.CurrentMap;
                string ProgramFor(MapObject actor) => map == caveMap || actor.Header.Pid == golden ? gecko : lessGecko;
                var native = world.Current.Map.AllObjects.Where(o => o.Header.Elevation == world.Location.Elevation
                    && o.Header.Pid is little or tough or golden && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid
                        && b.Program.Path == ProgramFor(o)))
                    .ToDictionary(o => o.Key);
                var targets = markers.Select(tile => native.Values.Single(o => o.Header.Tile == tile)).ToArray();
                if (world.Sheet.Perks.Rank(Perk.GeckoSkinning) != (skinning ? 1 : 0)
                    || targets.Any(o => world.IsDefeated(map, o.Key) || o.Inventory.Length != 0))
                    throw new InvalidOperationException($"{stage}: expected untouched native geckos and Gecko Skinning={skinning}.");

                var killed = new List<(string Key, int Pid, int Experience)>();
                var encounters = new List<string>();
                int startXp = world.Experience;
                int startDose = world.Radiation;
                string? bitingGecko = null;
                string TakeBite(CombatSession fight, KlamathTalkReport.FightDice dice, string program)
                {
                    for (int step = 0; !fight.Turn.Over && step < 40; step++)
                    {
                        var actor = fight.Active!;
                        if (actor.IsPlayer) { fight.Execute(CombatActionProposal.EndTurn(actor.Id)); continue; }
                        var bite = CombatActionProposal.Attack(actor.Id, "player");
                        if (native.TryGetValue(actor.Id, out var source) && ProgramFor(source) == program
                            && fight.Preview(bite) is { Status: CombatActionStatus.Ready, ToHit.Chance: > 0 })
                        {
                            var result = dice.Attack(fight, bite);
                            if (result.Events.OfType<AttackResolved>().Any(a => a.AttackerId == actor.Id && a.TargetId == "player" && a.Hit))
                            {
                                var exposure = result.Events.OfType<RadiationExposure>().ToArray();
                                if (program == gecko ? exposure is not [{ Dose: 1 }] || exposure[0].AttackerId != actor.Id : exposure.Length != 0)
                                    throw new InvalidOperationException($"{stage}: the verified bite did not match {program}'s radiation rules.");
                                return actor.Id;
                            }
                        }
                        CombatAi.TakeTurn(fight);
                    }
                    throw new InvalidOperationException($"{stage}: no {program} gecko could land a verified bite.");
                }
                foreach (var target in targets)
                {
                    for (int attempt = 0; !world.IsDefeated(map, target.Key); attempt++)
                    {
                        if (attempt >= native.Count) throw new InvalidOperationException($"{stage}: could not reach and kill {target.Key}.");
                        var live = world.EffectiveObject(map, target);
                        if (world.FindEncounter(world.Location) is not { } encounter)
                        {
                            Reach($"{stage}: walk towards gecko at {live.Header.Tile}", Beside(live.Header.Tile), allowPlacement: false);
                            encounter = world.FindEncounter(world.Location)
                                ?? throw new InvalidOperationException($"{stage}: nearby native gecko {target.Key} did not attack on sight.");
                        }
                        if (!native.ContainsKey(encounter.InitiatorKey))
                            throw new InvalidOperationException($"{stage}: {encounter.InitiatorKey} started combat instead of a gecko.");
                        var dice = new KlamathTalkReport.FightDice();
                        var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
                        var attacker = fight.Combatants.Single(c => c.Id == encounter.InitiatorKey);
                        if (attacker.Passive || attacker.Team != 49 || attacker.Ai?.Number != 26)
                            throw new InvalidOperationException($"{stage}: native gecko combat did not use team 49 and AI 26.");
                        if (bitingGecko == null && radioactiveBite.HasValue && encounter.FoeKeys.Any(k => native.TryGetValue(k, out var source)
                            && ProgramFor(source) == (radioactiveBite.Value ? gecko : lessGecko)))
                            bitingGecko = TakeBite(fight, dice, radioactiveBite.Value ? gecko : lessGecko);
                        int actions = KlamathTalkReport.FightToCompletion(fight, dice, (actor, foes) => foes
                            .Where(c => !c.Passive && native.ContainsKey(c.Id)).OrderByDescending(c => c.Id == target.Key)
                            .ThenBy(c => FalloutGrid.Distance(actor.Hex, c.Hex)).FirstOrDefault());
                        var deaths = fight.Log.OfType<CombatantDied>().ToArray();
                        if (!fight.Turn.Over || deaths.Length == 0 || deaths.Any(d => d.KillerId != "player" || !native.ContainsKey(d.CombatantId))
                            || world.CommitCombat(fight) != CombatCommitStatus.Ready)
                            throw new InvalidOperationException($"{stage}: gecko combat did not finish with native player kills ({actions} actions). "
                                + string.Join(" | ", fight.Log.OfType<AttackResolved>().TakeLast(5)));
                        encounters.Add(encounter.InitiatorKey);
                        foreach (var death in deaths)
                        {
                            int pid = native[death.CombatantId].Header.Pid;
                            int expectedXp = pid == golden ? 135 : pid == tough ? 60 : 55;
                            if (death.Experience != expectedXp || killed.Any(k => k.Key == death.CombatantId))
                                throw new InvalidOperationException($"{stage}: unexpected or duplicate XP for gecko {death.CombatantId}: {death.Experience}.");
                            killed.Add((death.CombatantId, pid, expectedXp));
                        }
                    }
                }
                int experience = killed.Sum(g => g.Experience);
                if (world.Experience != startXp + experience) throw new InvalidOperationException($"{stage}: gecko XP did not match the native prototypes.");
                int dose = radioactiveBite == true ? 1 : 0;
                if ((radioactiveBite.HasValue && bitingGecko == null) || world.Radiation != startDose + dose)
                    throw new InvalidOperationException($"{stage}: bite from {bitingGecko} gave {world.Radiation - startDose} rads, expected {dose}.");

                world = Saved($"{stage}: gecko corpses before loot");
                var pelts = new List<object>();
                int CountCarried(int pid) => world.Carried.Where(i => i.Source.Header.Pid == pid).Sum(i => i.Quantity);
                int littleBefore = CountCarried(276), goldenBefore = CountCarried(277);
                foreach (var dead in killed)
                {
                    var body = world.Defeated.Single(d => d.Map == map && d.Key == dead.Key);
                    var stock = world.ContainerContents(body.Key).Where(i => i.Quantity > 0).ToArray();
                    if (!skinning && stock.Length == 0) continue;
                    int expectedPelt = dead.Pid == golden ? 277 : 276;
                    if (!skinning || stock.Length != 1 || stock[0].Source.Header.Pid != expectedPelt || stock[0].Quantity != 1)
                        throw new InvalidOperationException($"{stage}: gecko {body.Key} did not have the expected Gecko Skinning loot.");
                    int before = CountCarried(expectedPelt);
                    Reach($"{stage}: walk to loot gecko at {body.Hex}", Beside(body.Hex), allowPlacement: false);
                    if (world.TakeItem(body.Key, stock[0].Key, 1, false) != ItemTakeStatus.Ready || CountCarried(expectedPelt) != before + 1)
                        throw new InvalidOperationException($"{stage}: could not take the native pelt PID {expectedPelt} from {body.Key}.");
                    pelts.Add(new { Body = body.Key, Pid = expectedPelt, stock[0].Source.Key });
                }
                int littlePelts = skinning ? killed.Count(g => g.Pid != golden) : 0;
                int goldenPelts = skinning ? killed.Count(g => g.Pid == golden) : 0;
                world = Saved($"{stage}: gecko corpses and loot after save/load");
                if (killed.Any(g => !world.IsDefeated(map, g.Key) || world.ContainerContents(g.Key).Any(i => i.Quantity > 0))
                    || CountCarried(276) != littleBefore + littlePelts || CountCarried(277) != goldenBefore + goldenPelts
                    || world.Radiation != startDose + dose)
                    throw new InvalidOperationException($"{stage}: reload changed the corpses or regenerated looted pelts.");
                return new { Stage = stage, Map = map, GeckoSkinning = skinning, Attackers = encounters,
                    Defeated = killed.Select(g => new { g.Key, g.Pid, g.Experience }).ToArray(), Experience = experience, Pelts = pelts,
                    BitingGecko = bitingGecko, RadiationGained = dose, Restored = true };
            }

            void CheckForgedPelts()
            {
                var checkpoint = world.Capture(catalog.Source.Sha256);
                if (checkpoint.Combat is not { GeckoPelts: { Length: > 0 } receipts } combat)
                    throw new InvalidOperationException("The trained cave hunt did not record its original pelt corpses.");
                var live = world.Current.Map.AllObjects.First(o => o.Header.Pid == 0x01000053 && !world.IsDefeated(caveMap, o.Key));
                foreach (var forgedReceipt in new[] { receipts[0], new SavedKlamathGeckoPelt(caveMap, live.Key) })
                {
                    var forged = checkpoint with { Combat = combat with { GeckoPelts = receipts.Append(forgedReceipt).ToArray() } };
                    try
                    {
                        WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(forged)),
                            catalog.Source.Sha256, world.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                    }
                    catch (InvalidDataException e) when (e.Message.Contains("gecko pelt", StringComparison.Ordinal)) { continue; }
                    throw new InvalidOperationException($"A duplicate or living gecko generated a pelt in a forged checkpoint ({forgedReceipt.Key}).");
                }
            }

            const int untrainedTarget = 20314;
            string untrainedKey = world.Current.Map.AllObjects.Single(o => o.Header.Tile == untrainedTarget
                && o.Header.Elevation == caveEntry.Elevation && o.Header.Pid == 0x01000050).Key;
            var untrainedHunt = GeckoHunt("Toxic without Gecko Skinning", new[] { untrainedTarget }, skinning: false, radioactiveBite: true);
            var unskinnedBody = world.Defeated.Single(d => d.Map == caveMap && d.Key == untrainedKey);

            void CheckUnskinned()
            {
                if (!world.Defeated.Contains(unskinnedBody) || world.ContainerContents(untrainedKey).Any(i => i.Quantity > 0)
                    || world.Radiation != 1)
                    throw new InvalidOperationException("After the Gecko Skinning lesson, the previously killed Little Gecko should still have an empty corpse and its bite should still account for one rad.");
            }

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
            Reach("walk to cave Smiley", Beside(smiley.Header.Tile), allowPlacement: false);
            int experience = world.Experience;
            int Global(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            int startKarma = Global(karma), startReputation = Global(localReputation);
            int SmileyLocal() => world.ScriptVariable(IntVariableScope.ScriptLocal, escortLocal, caveMap, smiley.Header.Sid);
            var talk = world.BeginScriptTalk(smiley.Key, false) ?? throw new InvalidOperationException("Smiley did not open the native cave dialogue.");
            string[] rescueDialogue = { "Node005", "Node007", "Node008", "Node009", "Node970" };
            foreach (string procedure in rescueDialogue) talk = Choose(talk, procedure);
            if (talk.Stop == IntDialogueStop.AwaitingMessage) talk = world.ChooseScriptTalk(0)!;
            if (talk.Stop != IntDialogueStop.Halted || SmileyLocal() != 1 || world.SmileyEscort is not { Map: caveMap, Elevation: 1 } escortStart
                || escortStart.Hex != smiley.Header.Tile || world.SmileyRescued || world.PartyMembers().Any(o => o.Key == smiley.Key) || world.Experience != experience)
                throw new InvalidOperationException($"Smiley did not start the cave escort without joining the party: {talk.Stop} {talk.Problem}.");
            world = Saved("Smiley following on elevation 1");
            // KLA-001 slice 29: the original RadAway (PID 48) of the elevation-1 box at 17248, in a fork of the escort. A fixture
            // dose (ExposeRadiation, 200 rads) makes its −25 / −50 / −75 visible; the cave's own geckos give 0–1 rad a bite.
            object RadAway()
            {
                var route = world;
                world = Saved("RadAway fork on elevation 1");
                var box = world.Current.Map.AllObjects.Single(o => o.Header.Tile == 17248 && o.Header.Elevation == 1
                    && o.Inventory.Any(i => i.Object.Header.Pid == RadiationDrugProfile.RadAwayPid));
                var native = box.Inventory.First(i => i.Object.Header.Pid == RadiationDrugProfile.RadAwayPid).Object;
                Reach("walk to the elevation-1 RadAway box", Beside(box.Header.Tile), allowPlacement: false);
                if (world.TakeItem(box.Key, native.Key, 2, false) != ItemTakeStatus.Ready)
                    throw new InvalidOperationException("The elevation-1 box did not yield its two original RadAway.");
                world.ExposeRadiation(200);
                int start = world.Radiation;
                world.TakeRadiationLines();
                CarriedItem Dose() => world.Carried.Single(c => c.Source.Key == native.Key);
                // Slice 30: the addiction roll random(1, 100) = 5 is within the PRO's 10%: GVAR 25 and a withdrawal 14400 minutes on.
                long firstDose = world.GameTime;
                if (world.UseDrug(Dose(), new CombatTests.Scripted(5), false).Status != DrugUseStatus.Ready || world.Radiation != start - 25
                    || !world.TakeRadiationLines().SequenceEqual(new[] { DrugLine(-25, RadiationRules.CurrentRadiationStat) })
                    || !world.RadAwayAddicted || world.ScriptVariable(IntVariableScope.GameGlobal, RadAwayAddictionRules.Global) != 1
                    || world.RadAwayWithdrawal != new SavedWithdrawal(firstDose + RadAwayAddictionRules.OnsetMinutes * 600L, true))
                    throw new InvalidOperationException($"RadAway's first effect left {world.Radiation} rads from {start}, addicted {world.RadAwayAddicted}.");
                world = Saved("RadAway acting");
                var stages = new List<int> { world.Radiation };
                foreach (var (minutes, total) in new[] { (120, 75), (120, 150) })
                {
                    world.AdvanceTime(minutes * 600);
                    var lines = world.TakeRadiationLines().Where(l => l.Contains(profile.GameMessage("stat", 137)!, StringComparison.Ordinal)).ToArray();
                    if (world.Radiation != start - total || lines.Length != 1)
                        throw new InvalidOperationException($"RadAway left {world.Radiation} rads after {minutes} more minutes.");
                    world = Saved($"RadAway {total} rads removed");
                    stages.Add(world.Radiation);
                }
                if (world.DrugEvents.Any(e => e.Pid == RadiationDrugProfile.RadAwayPid)) throw new InvalidOperationException("RadAway left events queued.");
                string nauseous = profile.GameMessage("perk", 1158)!, better = profile.GameMessage("item", 3)!;
                bool Says(string[] lines, string text) => lines.Contains(text, StringComparer.Ordinal);
                int resistance = world.Sheet.RadiationResistance, sick = Math.Max(0, resistance - 20);
                // The withdrawal starts at the onset: PERK_RADAWAY_ADDICTION's −20 resistance and its perk.msg description.
                world.AdvanceTime((int)(firstDose + RadAwayAddictionRules.OnsetMinutes * 600L - world.GameTime));
                long onset = world.GameTime;
                if (!world.InRadAwayWithdrawal || world.Sheet.RadiationResistance != sick || !Says(world.TakeRadiationLines(), nauseous)
                    || world.RadAwayWithdrawal != new SavedWithdrawal(onset + RadAwayAddictionRules.DurationMinutes * 600L, false))
                    throw new InvalidOperationException($"The RadAway withdrawal did not start at the onset: {world.RadAwayWithdrawal}, {world.Sheet.RadiationResistance}%.");
                world = Saved("RadAway withdrawal");
                if (!world.InRadAwayWithdrawal || world.Sheet.RadiationResistance != sick || world.ScriptVariable(IntVariableScope.GameGlobal, RadAwayAddictionRules.Global) != 1)
                    throw new InvalidOperationException("Save/load lost the RadAway withdrawal.");
                // A second dose while addicted ends the withdrawal now and restarts it after the onset; no new roll (Scripted is empty).
                long secondDose = world.GameTime;
                if (world.UseDrug(Dose(), new CombatTests.Scripted(), false).Status != DrugUseStatus.Ready || world.InRadAwayWithdrawal
                    || world.Sheet.RadiationResistance != resistance || !Says(world.TakeRadiationLines(), better)
                    || world.RadAwayWithdrawal != new SavedWithdrawal(secondDose + RadAwayAddictionRules.OnsetMinutes * 600L, true))
                    throw new InvalidOperationException($"The second RadAway did not restart the withdrawal: {world.RadAwayWithdrawal}.");
                world.AdvanceTime(RadAwayAddictionRules.OnsetMinutes * 600);
                if (!world.InRadAwayWithdrawal || !Says(world.TakeRadiationLines(), nauseous)) throw new InvalidOperationException("The restarted withdrawal did not start.");
                world.AdvanceTime(RadAwayAddictionRules.DurationMinutes * 600);
                if (world.RadAwayAddicted || world.RadAwayWithdrawal != null || world.Sheet.RadiationResistance != resistance
                    || world.ScriptVariable(IntVariableScope.GameGlobal, RadAwayAddictionRules.Global) != 0 || !Says(world.TakeRadiationLines(), better))
                    throw new InvalidOperationException("The RadAway withdrawal did not end after 10080 minutes.");
                world = Saved("RadAway addiction over");
                if (world.RadAwayAddicted || world.Sheet.RadiationResistance != resistance) throw new InvalidOperationException("Save/load revived the RadAway addiction.");
                var result = new { Box = box.Key, Item = native.Key, FixtureDose = 200, Start = start, Stages = stages, Restored = true,
                    Addiction = new { Roll = 5, Onset = onset - firstDose, Resistance = resistance, InWithdrawal = sick, Restarted = true,
                        EndedAfter = world.GameTime - onset } };
                world = route;
                return result;
            }
            object radAway = RadAway();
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

            // Slice 20: the escort fights. On the surface the geckos' fight takes Smiley in on the dude's team (kcsmiley
            // combat_p_proc: team 0 within 7 hexes, AI packet 24 from map_enter_p_proc), playing his own turns. Two copies of
            // this save: in one the dude fights the geckos beside him; in the other he turns on Smiley, whose damage_p_proc
            // sets GVAR 205 and whose destroy_p_proc sets GVAR 197 = 4 (dead), ending the escort.
            object SmileyCombatTrial()
            {
                WorldSession Copy(WorldSession from) => WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps,
                    CheckpointFile.Decode(CheckpointFile.Encode(from.Capture(catalog.Source.Sha256))), catalog.Source.Sha256, from.InitialMap,
                    runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                static bool Gecko(CombatantState c) => c.Pid is 0x01000050 or 0x01000051 or 0x01000053;
                int G(WorldSession w, int index) => w.ScriptVariable(IntVariableScope.GameGlobal, index);
                (CombatSession Fight, CombatantState Escort, KlamathTalkReport.FightDice Dice) Open(WorldSession w)
                {
                    var encounter = w.FindManualEncounter(w.Location) ?? throw new InvalidOperationException("The surface offered no live geckos for Smiley's fight.");
                    var dice = new KlamathTalkReport.FightDice();
                    var fight = w.BeginCombat(encounter, w.PlayerWeapon(), dice);
                    var escort = fight.Combatants.SingleOrDefault(c => c.Id == smiley.Key);
                    if (escort is not { IsPlayer: false, PartyMember: false, Passive: false, Elevation: 0, Ai.Number: 24 } || escort.Team != fight.Get("player").Team
                        || escort.Hex != w.SmileyEscort?.Hex || !w.IsSmileyCombatant(caveMap, smiley.Key))
                        throw new InvalidOperationException($"Smiley did not join the gecko fight as the dude's autonomous ally: {escort?.Team} {escort?.Ai?.Number}.");
                    return (fight, escort, dice);
                }

                var ally = Copy(world);
                int allyXp = ally.Experience;
                var (allyFight, allyEscort, allyDice) = Open(ally);
                // The fight lasts until every gecko is down or the dude ends it (CE: no automatic end), and the surface goo
                // burns him each round; he is kept standing, the trial being about Smiley's turns.
                allyFight.Cheats = new CombatCheats(PlayerInvulnerable: true);
                int allyActions = KlamathTalkReport.FightToCompletion(allyFight, allyDice, (player, foes) => foes.Where(c => Gecko(c) && c.Team != player.Team)
                    .OrderBy(c => FalloutGrid.Distance(player.Hex, c.Hex)).FirstOrDefault());
                var smileyBlows = allyFight.Log.OfType<AttackResolved>().Where(a => a.AttackerId == smiley.Key).ToArray();
                var allyStatus = ally.CommitCombat(allyFight);
                if (!allyFight.Turn.Over || allyStatus != CombatCommitStatus.Ready || smileyBlows.Length == 0 || smileyBlows.Any(a => !Gecko(allyFight.Get(a.TargetId))))
                    throw new InvalidOperationException($"The ally fight: {allyStatus}, {allyActions} actions, Smiley struck {smileyBlows.Length} times. "
                        + string.Join<CombatEvent>(" | ", allyFight.Log.Where(e => e is CombatantFleeing or CombatantDied or CombatantDisengaged or CombatLeft or TurnStarted).TakeLast(30)));
                bool allySurvived = allyEscort.Alive;
                if (allySurvived ? ally.SmileyEscort != new ActorLocation(caveMap, 0, allyEscort.Hex, allyEscort.Rotation) || ally.SmileyDead || G(ally, 205) != 0
                    : !ally.SmileyDead || ally.SmileyEscort != null)
                    throw new InvalidOperationException("Smiley's escort did not carry on from where the ally fight left him.");
                var allyLoaded = Copy(ally);
                if (allyLoaded.SmileyEscort != ally.SmileyEscort || allyLoaded.SmileyDead != ally.SmileyDead || allyLoaded.Experience != ally.Experience)
                    throw new InvalidOperationException("Save/load changed Smiley after the ally fight.");
                saves++;

                var traitor = Copy(world);
                int startXp = traitor.Experience, startKarma = G(traitor, 0);
                var (betrayal, betrayed, betrayalDice) = Open(traitor);
                betrayal.Cheats = new CombatCheats(PlayerInvulnerable: true); // the goo, as in the ally fight
                int betrayalActions = KlamathTalkReport.FightToCompletion(betrayal, betrayalDice, (player, foes) =>
                    foes.FirstOrDefault(c => c.Id == smiley.Key && c.Alive) ?? foes.Where(c => Gecko(c) && c.Team != player.Team)
                        .OrderBy(c => FalloutGrid.Distance(player.Hex, c.Hex)).FirstOrDefault());
                var death = betrayal.Log.OfType<CombatantDied>().FirstOrDefault(d => d.CombatantId == smiley.Key);
                var betrayalStatus = traitor.CommitCombat(betrayal);
                if (!betrayal.Turn.Over || betrayalStatus != CombatCommitStatus.Ready || death?.KillerId != "player")
                    throw new InvalidOperationException($"The betrayal: {betrayalStatus}, {betrayalActions} actions, killer {death?.KillerId}.");
                var corpse = traitor.Defeated.SingleOrDefault(d => d.Key == smiley.Key);
                if (G(traitor, 205) != 1 || G(traitor, rescueGlobal) != 4 || !traitor.SmileyDead || traitor.SmileyEscort != null || traitor.SmileyRescued
                    || corpse is not { Elevation: 0 } || corpse.Hex != betrayed.Hex || corpse.Experience != death.Experience)
                    throw new InvalidOperationException($"Smiley's death: G205={G(traitor, 205)} G197={G(traitor, rescueGlobal)}, corpse {corpse}.");
                var traitorLoaded = Copy(traitor);
                if (!traitorLoaded.SmileyDead || traitorLoaded.SmileyEscort != null || traitorLoaded.Experience != traitor.Experience
                    || traitorLoaded.Defeated.SingleOrDefault(d => d.Key == smiley.Key) != corpse || G(traitorLoaded, 0) != G(traitor, 0))
                    throw new InvalidOperationException("Save/load changed Smiley's death.");
                saves++;

                // combat_p_proc runs at each of Smiley's turns: with the dude 9-11 hexes off when the fight opens he stands
                // passive on team 43; once the dude walks within 7 hexes, his next turn puts him on team 0.
                var late = Copy(world);
                var lateNav = late.Current.Doors.Navigation(0);
                int escortHex = late.SmileyEscort!.Hex;
                int apart = Enumerable.Range(0, 40000).Where(h => HexNavigation.Valid(h) && lateNav.Walkable(h) && !lateNav.IsExit(h) && !lateNav.IsHazard(h)
                        && FalloutGrid.Distance(h, escortHex) is >= 9 and <= 11)
                    .First(h => lateNav.FindRoute(h, late.Location.Hex).Status == RouteStatus.Ready);
                late.Current.Travel.Arrive(new(caveMap, 0, apart, 0));
                var lateEncounter = late.FindManualEncounter(late.Location) ?? throw new InvalidOperationException("No fight could open apart from Smiley.");
                var lateDice = new KlamathTalkReport.FightDice();
                var lateFight = late.BeginCombat(lateEncounter, late.PlayerWeapon(), lateDice);
                lateFight.Cheats = new CombatCheats(PlayerInvulnerable: true);
                var lateEscort = lateFight.Combatants.SingleOrDefault(c => c.Id == smiley.Key)
                    ?? throw new InvalidOperationException("Smiley is not in the fight opened apart from him.");
                if (!lateEscort.Passive || lateEscort.Team != KlamathSmiley.Team)
                    throw new InvalidOperationException($"Smiley 9+ hexes off joined at once: team {lateEscort.Team}, passive {lateEscort.Passive}.");
                int lateTurns = 0;
                for (int guard = 0; guard < 200 && !lateFight.Turn.Over && lateEscort.Team != 0; guard++)
                {
                    var actor = lateFight.Active!;
                    if (!actor.IsPlayer) { CombatAi.TakeTurn(lateFight); continue; }
                    lateTurns++;
                    if (FalloutGrid.Distance(actor.Hex, lateEscort.Hex) >= 4
                        && lateFight.Movement.Path(actor, h => FalloutGrid.Distance(h, lateEscort.Hex) <= 3) is { Length: > 0 } path
                        && actor.StepsAffordable(path.Length) is int steps and > 0)
                        lateFight.Execute(CombatActionProposal.Move(actor.Id, path[steps - 1]));
                    lateFight.Execute(CombatActionProposal.EndTurn(actor.Id));
                }
                if (lateEscort.Team != 0 || lateEscort.Passive)
                    throw new InvalidOperationException($"Smiley did not join once the dude came near: team {lateEscort.Team}, {FalloutGrid.Distance(lateFight.Get("player").Hex, lateEscort.Hex)} hexes.");
                late.AbandonCombat();

                return new { Status = "SMILEY_COMBAT_OK", Team = allyEscort.Team, Packet = allyEscort.Ai!.Number, LateJoin = new { From = apart, DudeTurns = lateTurns },
                    Ally = new { Actions = allyActions, SmileyBlows = smileyBlows.Length, Survived = allySurvived, HitPoints = allyEscort.HitPoints,
                        EscortAfter = ally.SmileyEscort, Experience = ally.Experience - allyXp },
                    Betrayal = new { Actions = betrayalActions, Hurt = G(traitor, 205), Status197 = G(traitor, rescueGlobal), Corpse = corpse,
                        Experience = traitor.Experience - startXp, KillExperience = death.Experience, Karma = G(traitor, 0) - startKarma } };
            }
            var smileyCombat = SmileyCombatTrial();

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

            Open(TempleTravel.WorldMapDestination, PrologueWorldMap.Klamath);
            March(caveCenter);
            Enter(caveArea, caveMap);
            CheckUnskinned();
            var toxicHunt = GeckoHunt("Toxic with Gecko Skinning", new[] { 19123, 17908 }, skinning: true);
            CheckUnskinned();
            CheckForgedPelts();
            Open(TempleTravel.WorldMapDestination, caveCenter);
            March(PrologueWorldMap.Klamath);
            Enter(PrologueWorldMap.KlamathArea, downtown);
            int trapping = PrologueWorldMap.TrappingCaves;
            var trappingEntry = ExitArrival(trapping);
            Leg("hunt Downtown→Trapping Caves", TakeExit(trapping, allowPlacement: false), trappingEntry);
            var trappingHunt = GeckoHunt("Trapping with Gecko Skinning", new[] { 9495, 13112, 18309 }, skinning: true, radioactiveBite: false);
            var trappingReturn = ExitArrival(downtown);
            Leg("hunt Trapping Caves→Downtown", TakeExit(downtown, allowPlacement: false), trappingReturn);
            toxicTrip = new { Status = "TOXIC_CAVES_TRAVEL_OK", Ardin = ardin.Key, Dialogue = route, Area = caveArea, Position = caveCenter,
                RefusedBeforeDiscovery = true, KnownAfterDiscovery = true, CaveEntry = caveEntry, ExitHex = exitHex,
                CitySource = entrancesFile.Source, CityEntrance = caveEntrance, MapZeroMarkers = mapZero, Returned = returned, Restored = true,
                Smiley = new { Status = "SMILEY_RESCUE_OK", Key = smiley.Key, Dialogue = rescueDialogue, Descended = lowerCave,
                    RadAway = radAway, EscortStart = escortStart, EscortAtLadder = escortAtLadder, SurfaceArrival = surfaceArrival, EscortOnSurface = escortSurface,
                    SafetyHex = safetyHex, SmileySafeAt = savedInSafety.Header.Tile, Experience = 1000, Karma = 75, Reputation = 8,
                    DowntownState = Global(rescueGlobal), DowntownActor = new { townSmiley.Key, townSmiley.Header.Tile, townSmiley.Header.Elevation },
                    ArdinAcknowledged = true, GeckoSkinning = world.Sheet.Perks.Rank(Perk.GeckoSkinning), Restored = true, Combat = smileyCombat },
                Goo = gooTrial, Elevator = elevatorTrial, GeckoHunts = new { Status = "KLAMATH_GECKOS_OK", Untrained = untrainedHunt, Toxic = toxicHunt, Trapping = trappingHunt,
                    UnskinnedCorpseRemainedEmpty = true, RadiationAfterLesson = world.Radiation, ForgedPeltsRejected = true } };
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

        // KLA-001 slice 26: each Klamath map script's first run displays its "You have entered ..." line (message 100 of
        // its list) once; kladwtwn's adds Charisma over 5 to Klamath's reputation (GVAR 48). A Charisma 8 dude goes
        // Downtown → Mall → Downtown → Trapping Caves → Canyon → Rat Caves → Toxic Caves; a save keeps the maps entered.
        // KLA-001 slice 32: the caves' geckos walk on their own (zcgecko random(0, 200), zclgecko random(0, 2000) per critter_p_proc).
        object? geckoWander = null;
        if (rpu)
        {
            var trips = new List<object>();
            foreach (int map in new[] { 13, PrologueWorldMap.ToxicCaves })
            {
                var visitor = new WorldSession(Load, PrologueWorldMap.CampaignMaps, 3, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                visitor.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(6, 5, 5, 8, 4, 8, 4), new[] { CharacterTrait.HeavyHanded },
                    new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Lockpick, CharacterSkill.Speech }, 25, 0));
                if (visitor.LoadMapFromScript(map).Status != ExitStatus.Ready) throw new InvalidOperationException($"Could not enter map {map} for the gecko walk.");
                var scripts = visitor.Current.Map.ScriptBindings.Where(b => b.Program.Path is "scripts/zcgecko.int" or "scripts/zclgecko.int")
                    .ToDictionary(b => b.Sid, b => b.Program.Path);
                var geckos = visitor.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && scripts.ContainsKey(o.Header.Sid)
                    && (o.Header.Flags & HexNavigation.Hidden) == 0 && HexNavigation.Valid(o.Header.Tile)).ToArray();
                var start = geckos.ToDictionary(g => g.Key, g => (g.Header.Elevation, g.Header.Tile), StringComparer.Ordinal);
                var random = new SeededCombatRandom(0x6E0C);
                var walked = new HashSet<string>(StringComparer.Ordinal);
                for (int second = 0; second < 120; second++)
                {
                    var step = visitor.AdvanceTime(PoisonRules.TicksPerSecond, random);
                    if (step.Died || visitor.InCombat) throw new InvalidOperationException($"Waiting in map {map} hurt the dude or opened a fight.");
                    walked.UnionWith(step.Wandered.Where(start.ContainsKey));
                }
                (int Elevation, int Tile) At(MapObject g) { var o = visitor.EffectiveObject(map, g); return (o.Header.Elevation, o.Header.Tile); }
                var now = geckos.ToDictionary(g => g.Key, At, StringComparer.Ordinal);
                var moved = geckos.Where(g => now[g.Key] != start[g.Key]).ToArray();
                if (walked.Count == 0 || moved.Any(g => !walked.Contains(g.Key)) || moved.Any(g => now[g.Key].Elevation != start[g.Key].Elevation)
                    || visitor.Defeated.Count != 0)
                    throw new InvalidOperationException($"The geckos of map {map} did not walk on their own elevation ({walked.Count} walks).");
                var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(visitor.Capture(catalog.Source.Sha256)));
                var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, visitor.InitialMap,
                    runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                saves++;
                if (geckos.Any(g => { var o = loaded.EffectiveObject(map, g); return (o.Header.Elevation, o.Header.Tile) != now[g.Key]; }))
                    throw new InvalidOperationException($"Save/load moved the geckos of map {map}.");
                trips.Add(new { Map = map, Geckos = geckos.Length, Walked = walked.Count, Moved = moved.Length,
                    ByScript = moved.GroupBy(g => scripts[g.Header.Sid]).ToDictionary(x => x.Key, x => x.Count()), Restored = true });
            }
            geckoWander = trips;
        }
        object? entryTrial = null;
        if (rpu)
        {
            var visitor = new WorldSession(Load, PrologueWorldMap.CampaignMaps, 3, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
            visitor.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(6, 5, 5, 8, 4, 8, 4), new[] { CharacterTrait.HeavyHanded },
                new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Lockpick, CharacterSkill.Speech }, 25, 0));
            int reputation = visitor.ScriptVariable(IntVariableScope.GameGlobal, 48);
            var heard = new List<object>();
            foreach (var (map, list, first) in new[] { (PrologueWorldMap.Downtown, 219, true), (PrologueWorldMap.Mall, 963, true), (PrologueWorldMap.Downtown, 219, false),
                (13, 964, true), (48, 342, true), (11, 1486, true), (PrologueWorldMap.ToxicCaves, 311, true) })
            {
                if (visitor.LoadMapFromScript(map).Status != ExitStatus.Ready) throw new InvalidOperationException($"Could not load Klamath map {map} for its entry line.");
                string[] lines = visitor.TakeMapEntryLines();
                string expected = profile.Message(list, 100);
                if (first ? lines.Length != 1 || lines[0] != expected || expected.StartsWith("[msg", StringComparison.Ordinal) : lines.Length != 0)
                    throw new InvalidOperationException($"Map {map} showed [{string.Join(" | ", lines)}] on a {(first ? "first" : "repeated")} entry.");
                if (first) heard.Add(new { Map = map, List = list, Line = lines[0] });
                if (map == 11 && visitor.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) != 0)
                    throw new InvalidOperationException("klaratcv did not clear GVAR 27.");
            }
            int bonus = visitor.ScriptVariable(IntVariableScope.GameGlobal, 48) - reputation;
            if (bonus != 3) throw new InvalidOperationException($"Downtown's first run added {bonus} to GVAR 48 for Charisma 8 (expected 3).");
            var reloaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(visitor.Capture(catalog.Source.Sha256))),
                catalog.Source.Sha256, visitor.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
            saves++;
            if (reloaded.LoadMapFromScript(48).Status != ExitStatus.Ready || reloaded.TakeMapEntryLines().Length != 0
                || reloaded.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready || reloaded.TakeMapEntryLines().Length != 0
                || reloaded.ScriptVariable(IntVariableScope.GameGlobal, 48) != reputation + bonus)
                throw new InvalidOperationException("After save/load a Klamath map ran its first-run entry again.");
            entryTrial = new { Lines = heard, Charisma = 8, ReputationBonus = bonus, RatCavesLoadMapIndex = 0, RepeatedAfterLoad = false };
        }

        return new
        {
            Status = "KLAMATH_TRAVEL_OK", NukaRoute = nukaRoute, Unavailable = unavailable, Entry = entryTrial, GeckoWander = geckoWander, Legs = legs, LadderRoutes = ladderRoutes, WorldExits = worldExits,
            OnFoot = onFoot, PickedExperience = pickedXp, world.Experience, TemplateDoors = templateDoors, Entrances = entrances, EnteredMaps = world.EnteredMaps, Saves = saves,
            Canyon = canyonTrial, RatQuest = ratQuest, ToxicCavesWorldMapClosed = toxicWorldClosed, ToxicCaves = toxicTrip,
        };
    }
}

/// <summary>KLA-001 slice 31: the report's fight dice with one forced addiction roll (RadAway's random(1, 100)).</summary>
internal sealed class AddictionRoll : ICombatRandom
{
    private readonly ICombatRandom _inner;
    public int? Next { get; set; }
    public AddictionRoll(ICombatRandom inner) => _inner = inner;
    public int Between(int min, int max)
    {
        if ((min, max) == (1, 100) && Next is int forced) { Next = null; return forced; }
        return _inner.Between(min, max);
    }
}
