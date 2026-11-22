using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 4: runs the Klamath conversations (Maida, Sajag, Slim, the Duntons, Torr) on their RPU INT. For every
/// speaker on every Klamath map it explores the option paths breadth-first from a fresh session (bounded by depth and
/// count) and fails on any Unsupported stop. It then checks the effects the paths reach: gdialog_barter requests, any move
/// (only Sajag's room, move_to + 8 hours), load_map(14, 13) to the Grazing start with GVAR_LOAD_MAP_INDEX = 13, and save/load after each.
/// With no audited copy (Vanilla) every speaker must stay silent (NoScript).
/// </summary>
public static class KlamathTalkReport
{
    public const int MaxDepth = 7, MaxPaths = 400, MaxTalks = 2, Again = -1;

    private sealed record Speaker(string Program, int Map, string Npc, string Name, string Status, bool Funded = false, int Paths = 0, bool Exhausted = false,
        IReadOnlyDictionary<string, int>? Stops = null, int Replies = 0, int BarterRequests = 0, int SajagRoom = 0, int GrazingLoads = 0,
        int[]? FirstGrazingPath = null, IReadOnlyDictionary<int, int[]>? Experience = null);

    /// <summary>Option and call steps from each procedure to <paramref name="target"/> (procedure index to distance).</summary>
    private static Dictionary<int, int> StaticDistance(IntProgram program, string target)
    {
        var edges = new Dictionary<int, HashSet<int>>();
        foreach (var procedure in program.Procedures)
        {
            var code = program.ProcedureInstructions(procedure.Index).ToArray();
            for (int k = 2; k < code.Length; k++)
            {
                int? to = code[k].Opcode == 0x8005 && code[k - 1].Opcode == 0xC001 ? code[k - 1].OperandBits
                    : code[k].Opcode is 0x8121 or 0x811F && code[k - 2].Opcode == 0xC001 ? code[k - 2].OperandBits : null;
                if (to is int t && t >= 0 && t < program.Procedures.Count)
                {
                    if (!edges.TryGetValue(t, out var from)) edges[t] = from = new HashSet<int>();
                    from.Add(procedure.Index);
                }
            }
        }
        int goal = program.Procedures.First(p => p.Name == target).Index;
        var distance = new Dictionary<int, int> { [goal] = 0 };
        var queue = new Queue<int>();
        queue.Enqueue(goal);
        while (queue.Count > 0)
        {
            int at = queue.Dequeue();
            if (!edges.TryGetValue(at, out var froms)) continue;
            foreach (int from in froms)
                if (distance.TryAdd(from, distance[at] + 1)) queue.Enqueue(from);
        }
        return distance;
    }

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        int audited = KlamathMerchants.RpuPrograms.Keys.Count(path => profile.Program(path) != null);
        if (audited is not (0 or 5)) throw new InvalidOperationException($"Only {audited} of the 5 Klamath programs are audited.");
        var speakers = new List<Speaker>();
        int saves = 0;

        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        WorldSession Fresh(int map) => new(Load, PrologueWorldMap.CampaignMaps, map, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        // Downtown's unscripted containers that hold caps (RPU: two, 56 + 45): the dude walks next to each and takes them,
        // as a player would, so the paths that cost money (Sajag's room, his drinks) can run.
        // Walks the dude next to a tile on elevation 0, opening only unlocked doors (no lockpicks: their XP would mix in).
        var doorsOpened = new List<int>(); int[] fundingDoors = Array.Empty<int>();
        bool WalkNextTo(WorldSession world, int tile)
        {
            var targets = Enumerable.Range(0, 6).Select(r => FalloutGrid.Neighbor(tile, r)).OfType<int>().ToArray();
            for (int guard = 0; guard < 20 && !targets.Contains(world.Location.Hex); guard++)
            {
                HexRoute? Best(HexNavigation nav) => targets.Select(t => nav.FindRoute(world.Location.Hex, t))
                    .Where(r => r.Status == RouteStatus.Ready).OrderBy(r => r.Tiles.Length).FirstOrDefault();
                if (Best(world.Current.Doors.Navigation(0)) is { } direct) { world.Current.Travel.MoveTo(direct.Tiles[^1]); break; }
                var openable = new HexNavigation(world.Current.Map.AllObjects, 0, o => world.Current.Doors.Get(o.Key) is DoorState door
                    ? !door.IsLocked && !door.Scripted || world.Current.Doors.TemplateDoors.TryGetValue(o.Key, out var t) && !door.IsLocked && !t.TrapArmed
                        ? new(door.Flags | DoorSession.OpenDoorMask, door.OpenFlags | 1) : new(door.Flags, door.OpenFlags)
                    : new ObjectTraversalState(o.Header.Flags, o.State.TryGetValue("openFlags", out int f) ? f : null));
                if (Best(openable) is not { } route) break;
                int index = Array.FindIndex(route.Tiles, t => world.Current.Map.AllObjects.Any(o => o.Header.Tile == t && o.Header.Elevation == 0
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false }));
                if (index <= 0) break;
                var closed = world.Current.Map.AllObjects.First(o => o.Header.Tile == route.Tiles[index] && o.Header.Elevation == 0
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false });
                world.Current.Travel.MoveTo(route.Tiles[index - 1]);
                if (world.Current.Doors.Toggle(closed.Key, world.Location.Hex, 0, false) != DoorUseStatus.Ready) break;
                doorsOpened.Add(closed.Header.Tile);
            }
            return targets.Contains(world.Location.Hex);
        }
        int fundedCaps = 0, guidedRoom = 0;
        byte[]? fundedSave = null;
        WorldSession Funded(int map)
        {
            if (fundedSave != null)
                return WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(fundedSave), catalog.Source.Sha256,
                    PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
            var world = Fresh(map);
            int taken = 0;
            foreach (var box in world.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 0 && o.Header.Sid == -1 && o.Header.Elevation == 0
                && HexNavigation.Valid(o.Header.Tile) && o.Inventory.Any(e => e.Object.Header.Pid == 41)).OrderBy(o => o.Header.Tile))
            {
                if (!WalkNextTo(world, box.Header.Tile)) continue;
                foreach (var caps in box.Inventory.Where(e => e.Object.Header.Pid == 41).ToArray())
                    if (world.TakeItem(box.Key, caps.Object.Key, caps.Quantity, false) == ItemTakeStatus.Ready) taken += caps.Quantity;
            }
            fundedCaps = taken; fundingDoors = doorsOpened.ToArray();
            fundedSave = CheckpointFile.Encode(world.Capture(catalog.Source.Sha256));
            return world;
        }
        void Saved(WorldSession world, string what)
        {
            var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
            var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, PrologueWorldMap.Downtown,
                runtimePrototype: prototypes.Get, scriptProfile: () => profile);
            if (loaded.CurrentMap != world.CurrentMap || loaded.Location != world.Location || loaded.GameTime != world.GameTime
                || loaded.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal)
                    != world.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal))
                throw new InvalidOperationException($"Save/load changed the Klamath talk state after {what}.");
            saves++;
        }

        foreach (string program in KlamathMerchants.RpuPrograms.Keys)
        foreach (int mapId in PrologueWorldMap.KlamathMaps)
        {
            MapDocument map;
            try { map = Load(mapId); } catch (InvalidDataException) { continue; }
            var sids = map.ScriptBindings.Where(b => string.Equals(b.Program.Path, program, StringComparison.OrdinalIgnoreCase)).Select(b => b.Sid).ToHashSet();
            foreach (var npc in map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid)))
            foreach (bool funded in mapId == PrologueWorldMap.Downtown && audited == 5 ? new[] { false, true } : new[] { false })
            {
                if (audited == 0)
                {
                    var silent = Fresh(mapId).CanBeginScriptTalk(npc.Key, false);
                    if (silent != ScriptTalkStatus.NoScript) throw new InvalidOperationException($"{program} talks without an audited copy ({silent}).");
                    speakers.Add(new(program, mapId, npc.Key, profile.CritterName(map, npc), silent.ToString()));
                    continue;
                }
                var stops = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var replies = new HashSet<int>();
                int paths = 0, barter = 0, moved = 0, loads = 0; int[]? departure = null;
                var experience = new SortedDictionary<int, int[]>();
                var queue = new Queue<int[]>();
                queue.Enqueue(Array.Empty<int>());
                while (queue.Count > 0 && paths < MaxPaths)
                {
                    int[] path = queue.Dequeue(); paths++;
                    var world = funded ? Funded(mapId) : Fresh(mapId);
                    var start = world.Location; long time = world.GameTime; int xp = world.Experience;
                    ScriptTalkView view = world.BeginScriptTalk(npc.Key, false)
                        ?? throw new InvalidOperationException($"{program} on map {mapId} refused: {world.CanBeginScriptTalk(npc.Key, false)}.");
                    // -1 starts the next conversation with the same speaker once the last one has ended (met-before branches).
                    foreach (int choice in path)
                        if (choice == Again && view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId)
                            view = world.BeginScriptTalk(npc.Key, false) ?? throw new InvalidOperationException($"{program}: the next talk refused.");
                        else if (view.Open) view = world.ChooseScriptTalk(choice) ?? throw new InvalidOperationException($"{program}: the talk vanished.");
                    if (view.Stop == IntDialogueStop.Unsupported)
                        throw new InvalidOperationException($"{program} on map {mapId}, path [{string.Join(",", path)}]: {view.Problem}");
                    stops[view.Stop.ToString()] = stops.GetValueOrDefault(view.Stop.ToString()) + 1;
                    if (view.ReplyMessage >= 0) replies.Add(view.ReplyMessage);
                    if (view.Stop == IntDialogueStop.Halted && world.Experience > xp) experience.TryAdd(world.Experience - xp, path);
                    if (view.BarterRequest != null && view.Open) barter++;
                    if (view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId && world.Location.Hex != start.Hex)
                    {
                        // Sajag's Node950: 20 caps, the room at 15712 on the dude's elevation, 8 hours (game_ticks(28800)).
                        if (program != "scripts/kcsajag.int" || world.Location.Hex != 15712 || world.Location.Elevation != start.Elevation
                            || world.GameTime - time != 288000)
                            throw new InvalidOperationException($"{program}: unexpected move to {world.Location.Hex} (+{world.GameTime - time} ticks).");
                        if (moved++ == 0) Saved(world, "Sajag's room");
                    }
                    if (view.MapLoad != null)
                    {
                        if (view.MapLoad != ExitStatus.Ready || world.CurrentMap != KlamathMerchants.GrazingMap || world.Location.Hex != 17704
                            || world.Location.Elevation != 0 || world.Location.Rotation != 1
                            || world.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) != KlamathMerchants.GrazingStartParam)
                            throw new InvalidOperationException($"{program}: load_map did not reach the Grazing start ({view.MapLoad}, {world.Location}).");
                        if (loads++ == 0) { Saved(world, $"{program} load_map"); departure = path; }
                    }
                    if (view.Open && path.Length < MaxDepth)
                        for (int i = 0; i < Math.Max(1, view.Options.Length); i++) queue.Enqueue(path.Append(i).ToArray());
                    else if (view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId && path.Count(c => c == Again) < MaxTalks - 1 && path.Length < MaxDepth)
                        queue.Enqueue(path.Append(Again).ToArray());
                }
                speakers.Add(new(program, mapId, npc.Key, profile.CritterName(map, npc), "Ready", funded, paths, queue.Count == 0, stops, replies.Count, barter, moved, loads, departure, experience));
            }
        }

        // Guided runs: the option that is statically closest to a target procedure (option and call edges of the INT), with
        // up to three conversations in a row, from the funded Downtown session. They report what each target gave.
        var guided = new List<object>();
        if (audited == 5)
            foreach (var (program, target) in new[] { ("scripts/kcsajag.int", "Node950"), ("scripts/kcsajag.int", "Node013"),
                ("scripts/kcdunton.int", "Node009"), ("scripts/kcdunton.int", "Node902"), ("scripts/kcmaida.int", "node020") })
            {
                var code = profile.Program(program)!;
                var distance = StaticDistance(code, target);
                int goal = code.Procedures.First(p => p.Name == target).Index;
                var downtown = Load(PrologueWorldMap.Downtown);
                var sids = downtown.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                foreach (var npc in downtown.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid)).Take(1))
                {
                    var world = Funded(PrologueWorldMap.Downtown);
                    int xp = world.Experience; var start = world.Location; long time = world.GameTime; var route = new List<string>();
                    bool reached = false;
                    for (int talk = 0; talk < 3 && !reached && world.CurrentMap == PrologueWorldMap.Downtown; talk++)
                    {
                        var view = world.BeginScriptTalk(npc.Key, false);
                        for (int step = 0; view is { Open: true } && step < 16; step++)
                        {
                            int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                                : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                    .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                            if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length)
                            {
                                route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                                reached |= view.OptionProcedures[pick] == goal;
                            }
                            view = world.ChooseScriptTalk(pick);
                        }
                        if (view?.Stop == IntDialogueStop.Unsupported) throw new InvalidOperationException($"{program} guided to {target}: {view.Problem}");
                        route.Add("|");
                    }
                    bool moved = world.CurrentMap == PrologueWorldMap.Downtown && world.Location.Hex != start.Hex;
                    if (moved)
                    {
                        if (program != "scripts/kcsajag.int" || world.Location.Hex != 15712 || world.GameTime - time < 288000)
                            throw new InvalidOperationException($"{program}: unexpected move to {world.Location} after {target}.");
                        guidedRoom++;
                        Saved(world, "Sajag's room (guided)");
                    }
                    guided.Add(new { Program = program, Target = target, Reached = reached, Experience = world.Experience - xp, Moved = moved,
                        Route = string.Join(" ", route) });
                }
            }

        if (audited == 5)
        {
            // Each merchant's barter request and both Grazing departures must be reachable within the explored paths.
            int Sum(string program, Func<Speaker, int> field) => speakers.Where(s => s.Program == program).Sum(field);
            foreach (string merchant in new[] { "scripts/kcmaida.int", "scripts/kcsajag.int", "scripts/kcslim.int", "scripts/kcdunton.int" })
                if (Sum(merchant, s => s.BarterRequests) == 0) throw new InvalidOperationException($"{merchant}: no gdialog_barter request reached.");
            // Sajag's room (Node950) and the quest XP nodes are gated by state a fresh session lacks (Klamath reputation,
            // 350 caps, quest steps): the guided runs report how far they get; KlamathTests covers move_to itself.
            if (fundedCaps != 101) throw new InvalidOperationException($"The Downtown containers gave {fundedCaps} caps, not 56 + 45.");
            if (Sum("scripts/kcdunton.int", s => s.GrazingLoads) == 0 || Sum("scripts/kctorr.int", s => s.GrazingLoads) == 0)
                throw new InvalidOperationException("A Grazing departure was not reached.");
        }
        // KLA-001 4b: the boxes' restock read from their pinned RPU bytecode, and what the MAP puts in each box.
        var boxes = KlamathMerchants.BoxPrograms.Select(pair =>
        {
            var downtownMap = Load(PrologueWorldMap.Downtown);
            var box = KlamathMerchants.Box(downtownMap, pair.Key);
            BoxRestockScript? restock = null;
            try { restock = KlamathBoxRestock.Match(IntProgram.Read(data.Read(pair.Value))); } catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
            if (audited == 5 && restock == null) throw new InvalidOperationException($"{pair.Value}: the restock does not match its audited shape.");
            return new
            {
                Variable = pair.Key, Program = pair.Value, Box = box?.Key, Tile = box?.Header.Tile, Restock = restock?.Items, restock?.PeriodTicks,
                QuestOverlap = restock?.Items.Where(i => restock.QuestPids.Contains(i.Pid)).Select(i => i.Pid).ToArray(),
                MapContents = box?.Inventory.GroupBy(e => e.Object.Header.Pid).ToDictionary(g => g.Key, g => g.Sum(e => e.Quantity)),
            };
        }).ToArray();
        // KLA-001 4b: the restock a new Downtown session runs, then a real trade with each merchant: a guided talk up to its
        // gdialog_barter procedure, the barter screen's market (box goods included), buying one box item, selling it back.
        var trades = new List<object>(); object? corpseCheck = null, boxPlacement = null, surplusCheck = null;
        object? restocked = null;
        if (audited == 5)
        {
            var start = Fresh(PrologueWorldMap.Downtown);
            var downtownMap = Load(PrologueWorldMap.Downtown);
            restocked = KlamathMerchants.BoxPrograms.Select(pair =>
            {
                var box = KlamathMerchants.Box(downtownMap, pair.Key)!;
                var script = KlamathBoxRestock.Match(IntProgram.Read(data.Read(pair.Value)))!;
                var held = start.ContainerContents(box.Key).GroupBy(i => i.Source.Header.Pid).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
                foreach (var item in script.Items)
                {
                    int have = held.GetValueOrDefault(item.Pid);
                    if (have != 0 && (have < item.Min || have > item.Max) || have == 0 && item.Chance == 100 && item.Min > 0)
                        throw new InvalidOperationException($"{pair.Value}: PID {item.Pid} restocked to {have}, outside {item.Min}..{item.Max} at {item.Chance}%.");
                }
                int next = start.ScriptVariable(IntVariableScope.ScriptLocal, KlamathBoxRestock.NextRestockLocal, PrologueWorldMap.Downtown, box.Header.Sid);
                if (next != start.GameTime + script.PeriodTicks) throw new InvalidOperationException($"{pair.Value}: next restock at {next}.");
                return new { Program = pair.Value, Units = held.Values.Sum(), Pids = held.Count, NextRestock = next };
            }).ToArray();
            Saved(start, "the first restock");

            foreach (var (program, procedure) in new[] { ("scripts/kcmaida.int", "maida_barter"), ("scripts/kcsajag.int", "sajagbarter"),
                ("scripts/kcdunton.int", "duntonbarter"), ("scripts/kcslim.int", "slimbarter") })
            {
                int mapId = program == "scripts/kcslim.int" ? PrologueWorldMap.Mall : PrologueWorldMap.Downtown;
                var map = Load(mapId);
                var code = profile.Program(program)!;
                var distance = StaticDistance(code, procedure);
                var sids = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                var npc = map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid));
                var world = mapId == PrologueWorldMap.Downtown ? Funded(mapId) : Fresh(mapId);
                doorsOpened.Clear();
                if (!WalkNextTo(world, world.EffectiveObject(mapId, npc).Header.Tile)) { trades.Add(new { Program = program, Reached = false, Route = "no walk" }); continue; }
                int[] doors = doorsOpened.ToArray();
                ScriptTalkView? view = null; var route = new List<string>();
                for (int talk = 0; talk < 3 && view?.BarterRequest == null; talk++)
                {
                    view = world.BeginScriptTalk(npc.Key, false);
                    for (int step = 0; view is { Open: true } && view.BarterRequest == null && step < 16; step++)
                    {
                        int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                            : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                        if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length) route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                        view = world.ChooseScriptTalk(pick);
                    }
                    if (view?.Stop == IntDialogueStop.Unsupported) throw new InvalidOperationException($"{program} towards {procedure}: {view.Problem}");
                }
                if (view?.BarterRequest == null || !view.Open) { trades.Add(new { Program = program, Reached = false, Route = string.Join(" ", route) }); continue; }
                var market = world.InspectBarter(npc.Key, false) ?? throw new InvalidOperationException($"{program}: the barter request opened no market.");
                var box = world.MerchantBox(map, npc);
                var boxLines = market.Stock.Where(l => box != null && l.Owner == box.Key).ToArray();
                if (box != null && boxLines.Length == 0) throw new InvalidOperationException($"{program}: the market shows none of the box's goods.");
                // Buy the cheapest box item (any item for Slim) with caps the dude carries, then sell it back.
                var want = (boxLines.Length > 0 ? boxLines : market.Stock).Where(l => l.Source.Header.Pid != 41).OrderBy(l => l.Cost).FirstOrDefault();
                var caps = market.Player.FirstOrDefault(l => l.Source.Header.Pid == 41);
                string bought = "-", soldBack = "-";
                if (want != null && caps != null)
                {
                    var status = world.CommitBarter(market, new[] { new BarterOffer(caps.Key, caps.Quantity) }, new[] { new BarterOffer(want.Key, 1) }, false);
                    bought = status.ToString();
                    if (status == BarterTradeStatus.Ready)
                    {
                        if (box != null && world.Current.Items.BoxStockQuantity(want.Key) != (want.Quantity - 1))
                            throw new InvalidOperationException($"{program}: buying left {world.Current.Items.BoxStockQuantity(want.Key)} in the box, not {want.Quantity - 1}.");
                        Saved(world, $"{program} purchase");
                        var again = world.InspectBarter(npc.Key, false)!;
                        var mine = again.Player.First(l => l.Source.Key == want.Source.Key);
                        var back = world.CommitBarter(again, new[] { new BarterOffer(mine.Key, 1) }, Array.Empty<BarterOffer>(), false);
                        soldBack = back.ToString();
                        if (back == BarterTradeStatus.Ready && box != null && world.Current.Items.BoxStockQuantity(want.Key) != want.Quantity)
                            throw new InvalidOperationException($"{program}: selling back did not return the unit to the box.");
                    }
                }
                trades.Add(new { Program = program, Reached = true, Doors = doors, Modifier = view.BarterRequest, Lines = market.Stock.Length, BoxLines = boxLines.Length,
                    Item = want?.Source.Header.Pid, Bought = bought, SoldBack = soldBack, Route = string.Join(" ", route) });
            }
            if (trades.Count(t => (bool)t.GetType().GetProperty("Reached")!.GetValue(t)!) == 0) throw new InvalidOperationException("No merchant barter was reached.");

            // KLA-001: the three boxes stand outside the playable area: from the dude's entry no neighbour hex of any of them is
            // reachable, even with every door open and the critters ignored. Their lock (LVAR 0) never meets the player, and
            // their goods leave only by barter or by the merchant's corpse.
            {
                var map = Load(PrologueWorldMap.Downtown);
                var probe = Fresh(PrologueWorldMap.Downtown);
                var everyDoorOpen = new HexNavigation(map.AllObjects.Where(o => o.Header.Pid >> 24 != 1), 0, o => probe.Current.Doors.Get(o.Key) is DoorState d
                    ? new(d.Flags | DoorSession.OpenDoorMask, d.OpenFlags | 1)
                    : new ObjectTraversalState(o.Header.Flags, o.State.TryGetValue("openFlags", out int f) ? f : null));
                var reach = everyDoorOpen.ReachableFrom(probe.Location.Hex);
                var placed = KlamathMerchants.BoxPrograms.Select(pair => KlamathMerchants.Box(map, pair.Key)!)
                    .Select(b => new { b.Header.Tile, Reachable = Enumerable.Range(0, 6).Select(r => FalloutGrid.Neighbor(b.Header.Tile, r)).OfType<int>()
                        .Count(t => reach.Distance(t) >= 0) }).ToArray();
                if (placed.Any(b => b.Reachable != 0) || reach.Count < 1000)
                    throw new InvalidOperationException("A Klamath box is reachable from the town: " + string.Join(", ", placed.Select(b => $"{b.Tile}:{b.Reachable}")));
                // The merchants' own MAP goods against their box's list: a talk moves them there, so the surplus may destroy them.
                var goods = new[] { "scripts/kcmaida.int", "scripts/kcsajag.int", "scripts/kcdunton.int" }.Select(program =>
                {
                    var bound = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                    var npc = map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && bound.Contains(o.Header.Sid));
                    var merchantBox = probe.MerchantBox(map, npc)!;
                    var listed = KlamathBoxRestock.Match(IntProgram.Read(data.Read(map.ScriptBindings.First(b => b.Sid == merchantBox.Header.Sid).Program.Path)))!
                        .Items.Select(i => i.Pid).ToHashSet();
                    return new { Program = program, Goods = npc.Inventory.Select(e => new { e.Object.Header.Pid, e.Quantity }).ToArray(),
                        Listed = npc.Inventory.Where(e => listed.Contains(e.Object.Header.Pid)).Select(e => e.Object.Header.Pid).ToArray() };
                }).ToArray();
                if (!goods.Single(g => g.Program == "scripts/kcsajag.int").Listed.Order().SequenceEqual(new[] { 29, 299 }) || goods.Count(g => g.Listed.Length != 0) != 1)
                    throw new InvalidOperationException("The merchants' own goods on their box's list changed: " + System.Text.Json.JsonSerializer.Serialize(goods));
                boxPlacement = new { Boxes = placed, TownHexes = reach.Count, MerchantGoods = goods };
            }

            // The restock's surplus destroys goods the player sold and the merchant's own: five units of PID 284 bought from Dunton
            // and sold to Maida exceed Buckner's box (2..4); a talk with Sajag moves his PIDs 29 and 299 to his box. With every
            // random() at its minimum, two days on the restock leaves Buckner's box 2 of them (none of its own) and Sajag's
            // box none of 29 and 299 (target 0): the surplus took the box's own units first, then the sold, then Sajag's.
            {
                var map = Load(PrologueWorldMap.Downtown);
                MapObject Merchant(string program)
                {
                    var bound = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                    return map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && bound.Contains(o.Header.Sid));
                }
                ScriptTalkView? ToBarter(WorldSession world, string program, string procedure, MapObject npc)
                {
                    var code = profile.Program(program)!;
                    var distance = StaticDistance(code, procedure);
                    if (!WalkNextTo(world, world.EffectiveObject(PrologueWorldMap.Downtown, npc).Header.Tile)) return null;
                    ScriptTalkView? view = null; var route = new List<string>();
                    for (int talk = 0; talk < 3 && view?.BarterRequest == null; talk++)
                    {
                        view = world.BeginScriptTalk(npc.Key, false);
                        for (int step = 0; view is { Open: true } && view.BarterRequest == null && step < 16; step++)
                        {
                            int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                                : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                    .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                            if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length) route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                            view = world.ChooseScriptTalk(pick);
                        }
                    }
                    return view is { Open: true, BarterRequest: not null } ? view : null;
                }
                void EndTalk(WorldSession world, ScriptTalkView view, string program)
                {
                    var code = profile.Program(program)!;
                    var distance = StaticDistance(code, "Node999");
                    var route = new List<string>();
                    for (int step = 0; view.Open && step < 30; step++)
                    {
                        int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                            : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                        if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length) route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                        view = world.ChooseScriptTalk(pick)!;
                    }
                    if (view.Open) throw new InvalidOperationException($"{program}'s talk did not end: {string.Join(" ", route)}.");
                }
                const int pid = 284, sold = 5;
                var world = Funded(PrologueWorldMap.Downtown);
                var dunton = Merchant("scripts/kcdunton.int");
                var duntonView = ToBarter(world, "scripts/kcdunton.int", "duntonbarter", dunton) ?? throw new InvalidOperationException("Dunton's barter was not reached.");
                var market = world.InspectBarter(dunton.Key, false)!;
                var line = market.Stock.First(l => l.Source.Header.Pid == pid);
                var caps = market.Player.Where(l => l.Source.Header.Pid == 41).ToArray();
                // The fewest caps Dunton takes for the five units (an overpayment would be lost, as in the CE barter screen).
                int price = Enumerable.Range(1, caps.Sum(c => c.Quantity)).FirstOrDefault(c => BarterRules.Evaluate(new[] { (41, caps[0].Cost, caps[0].Weight, c) },
                    new[] { (pid, line.Cost, line.Weight, sold) }, market.Pricing, market.Weight, market.Capacity).Status == BarterTradeStatus.Ready);
                if (price == 0) throw new InvalidOperationException($"{caps.Sum(c => c.Quantity)} caps do not buy {sold} units of PID {pid} from Dunton.");
                var payment = new List<BarterOffer>();
                for (int i = 0, due = price; due > 0; i++) { int part = Math.Min(due, caps[i].Quantity); payment.Add(new BarterOffer(caps[i].Key, part)); due -= part; }
                var bought = world.CommitBarter(market, payment, new[] { new BarterOffer(line.Key, sold) }, false);
                if (bought != BarterTradeStatus.Ready) throw new InvalidOperationException($"Buying from Dunton: {bought}.");
                EndTalk(world, duntonView, "scripts/kcdunton.int");
                var maida = Merchant("scripts/kcmaida.int");
                var box = world.MerchantBox(map, maida)!;
                var stockKey = $"grant:script:{PrologueWorldMap.Downtown}:{box.Key}:{pid}";
                int Units(WorldSession w) => w.ContainerContents(box.Key).Where(l => l.Source.Header.Pid == pid).Sum(l => l.Quantity);
                int Carried(WorldSession w) => w.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity);
                int stock = world.Current.Items.BoxStockQuantity(stockKey);
                var maidaView = ToBarter(world, "scripts/kcmaida.int", "maida_barter", maida) ?? throw new InvalidOperationException("Maida's barter was not reached.");
                var sell = world.InspectBarter(maida.Key, false)!;
                var mine = sell.Player.First(l => l.Source.Header.Pid == pid);
                var gave = world.CommitBarter(sell, new[] { new BarterOffer(mine.Key, sold) }, Array.Empty<BarterOffer>(), false);
                if (gave != BarterTradeStatus.Ready || Units(world) != stock + sold || Carried(world) != 0)
                    throw new InvalidOperationException($"Selling to Maida: {gave}, box {Units(world)} (stock {stock} + {sold}), carried {Carried(world)}.");
                EndTalk(world, maidaView, "scripts/kcmaida.int");
                var sajag = Merchant("scripts/kcsajag.int");
                var sajagBox = world.MerchantBox(map, sajag)!;
                int Sajags(WorldSession w) => w.ContainerContents(sajagBox.Key).Where(l => l.Source.Header.Pid is 29 or 299).Sum(l => l.Quantity);
                int sajagsBefore = Sajags(world);
                if (!WalkNextTo(world, world.EffectiveObject(PrologueWorldMap.Downtown, sajag).Header.Tile)) throw new InvalidOperationException("Sajag is out of reach.");
                EndTalk(world, world.BeginScriptTalk(sajag.Key, false)!, "scripts/kcsajag.int");
                if (Sajags(world) != sajagsBefore + 2) throw new InvalidOperationException("Sajag's talk did not move his goods to his box.");
                Saved(world, "goods sold to Buckner's box and Sajag's in his");
                int NextRestock(WorldSession w, MapObject b) => w.ScriptVariable(IntVariableScope.ScriptLocal, KlamathBoxRestock.NextRestockLocal, PrologueWorldMap.Downtown, b.Header.Sid);
                int next = Math.Max(NextRestock(world, box), NextRestock(world, sajagBox));
                world.AdvanceTime(next - (int)world.GameTime + 1);
                world.ScriptRandom = (min, _) => min;
                if (world.DebugTeleport(PrologueWorldMap.Mall) == null || world.DebugTeleport(PrologueWorldMap.Downtown) == null)
                    throw new InvalidOperationException("Could not re-enter Downtown.");
                int left = Units(world), own = world.Current.Items.BoxStockQuantity(stockKey);
                if (left != 2 || own != 0 || Carried(world) != 0 || Sajags(world) != 0 || NextRestock(world, box) <= next || NextRestock(world, sajagBox) <= next)
                    throw new InvalidOperationException($"After the restock Buckner's box holds {left} (restock's own {own}), the dude {Carried(world)}, Sajag's box {Sajags(world)}.");
                var reloaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
                if (Units(reloaded) != left || Carried(reloaded) != 0 || reloaded.Current.Items.BoxStockQuantity(stockKey) != 0 || Sajags(reloaded) != 0)
                    throw new InvalidOperationException("Save/load changed the restocked boxes.");
                saves++;
                // Sajag's corpse would hold his box: neither destroyed good comes back there.
                reloaded.DebugDefeat(sajag.Key);
                if (reloaded.ContainerContents(sajag.Key).Any(l => l.Source.Header.Pid is 29 or 299 && l.Quantity > 0))
                    throw new InvalidOperationException("A destroyed good came back in Sajag's corpse.");
                surplusCheck = new { Pid = pid, Price = price, RestockOwnBefore = stock, Sold = sold, AfterRestock = left, DestroyedSold = sold - left,
                    DestroyedOwn = stock, SajagGoodsBefore = sajagsBefore + 2, SajagGoodsAfter = 0 };
            }

            // The CE moves around the talk and the death, on Sajag: a finished talk leaves his own goods in his box
            // (talk_p_proc: self_obj -> box); her death puts the box's goods in her corpse (destroy_p_proc: box -> self_obj).
            {
                var map = Load(PrologueWorldMap.Downtown);
                var sids = map.ScriptBindings.Where(b => b.Program.Path == "scripts/kcsajag.int").Select(b => b.Sid).ToHashSet();
                var maida = map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid));
                var world = Funded(PrologueWorldMap.Downtown);
                var box = world.MerchantBox(map, maida)!;
                int own = maida.Inventory.Sum(e => e.Quantity), boxBefore = world.ContainerContents(box.Key).Sum(l => l.Quantity);
                var view = world.BeginScriptTalk(maida.Key, false)!;
                for (int step = 0; view.Open && step < 20; step++) view = world.ChooseScriptTalk(view.OptionProcedureNames.ToList().FindIndex(n => n == "Node999") is int bye and >= 0 ? bye : 0)!;
                if (view.Stop != IntDialogueStop.Halted) throw new InvalidOperationException($"Maida's talk did not end ({view.Stop}).");
                int mine = world.ContainerContents(maida.Key).Sum(l => l.Quantity), boxAfter = world.ContainerContents(box.Key).Sum(l => l.Quantity);
                if (mine != 0 || boxAfter != boxBefore + own) throw new InvalidOperationException($"After the talk Maida holds {mine} and the box {boxAfter} (was {boxBefore} + {own}).");
                Saved(world, "Maida's goods in the box");
                world.DebugDefeat(maida.Key);
                int corpse = world.ContainerContents(maida.Key).Sum(l => l.Quantity), emptied = world.ContainerContents(box.Key).Sum(l => l.Quantity);
                if (corpse != boxAfter || emptied != 0) throw new InvalidOperationException($"Maida's corpse holds {corpse} and the box {emptied} (box had {boxAfter}).");
                var stockLine = world.ContainerContents(maida.Key).First(l => world.Current.Items.IsBoxStock(l.Key) && l.Source.Header.Pid != 41);
                int carriedBefore = world.Current.Items.Carried.Where(c => c.Source.Key == stockLine.Key).Sum(c => c.Quantity);
                if (!WalkNextTo(world, world.EffectiveObject(PrologueWorldMap.Downtown, maida).Header.Tile)) throw new InvalidOperationException("Maida's corpse is out of reach.");
                var took = world.TakeItem(maida.Key, stockLine.Key, 1, false);
                if (took != ItemTakeStatus.Ready || world.Current.Items.Carried.Where(c => c.Source.Key == stockLine.Key).Sum(c => c.Quantity) != carriedBefore + 1)
                    throw new InvalidOperationException($"Looting box goods from Maida's corpse: {took}.");
                // No save here: the combat checkpoint keeps only the deaths of a MAP's encounter critters, and Klamath has no
                // combat yet (COM-004 is the Temple's), so a merchant cannot die in play; the corpse rule waits for it.
                corpseCheck = new { Own = own, BoxBefore = boxBefore, BoxAfterTalk = boxAfter, Corpse = corpse, Looted = stockLine.Source.Header.Pid };
            }
        }
        return new { Status = "KLAMATH_TALK_OK", BoxPlacement = boxPlacement, Surplus = surplusCheck, MerchantCorpse = corpseCheck, FundingDoors = fundingDoors, Restocked = restocked, Trades = trades, Boxes = boxes, FundedCaps = fundedCaps, Guided = guided, AuditedPrograms = audited, profile.GrazingStart, Saves = saves, Speakers = speakers };
    }
}
