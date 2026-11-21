using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>
/// KLA-001 travel on the installed data, starting in Klamath Downtown: every exit grid of Downtown and back, the Mall manhole
/// and ladder into the Rat Caves and every Rat Caves ladder (same map for map 0), the Grazing Area by load_map (kcdunton/kctorr
/// Node975/Node020), the world map from Downtown (map -2 and map 0 exit grids) and the town entrances that open after a visit.
/// Each leg is saved and restored. Maps the catalog refuses (Vanilla klaratcv/klagraz, header index -1) are reported unavailable.
/// </summary>
public static class KlamathTravelReport
{
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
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
        var world = new WorldSession(Load, PrologueWorldMap.CampaignMaps, PrologueWorldMap.Downtown, scriptProfile: () => profile);
        var legs = new List<object>();
        int saves = 0, ladderRotation = -1;

        void Saved(string leg)
        {
            var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
            var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, PrologueWorldMap.Downtown, scriptProfile: () => profile);
            if (loaded.CurrentMap != world.CurrentMap || loaded.Location != world.Location || !loaded.EnteredMaps.SequenceEqual(world.EnteredMaps)
                || loaded.OnWorldMap != world.OnWorldMap || loaded.Experience != world.Experience)
                throw new InvalidOperationException($"Save/load changed the Klamath trip after {leg}.");
            saves++;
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
        void Reach(string leg, int[] targets)
        {
            int from = world.Location.Hex, elevation = world.Location.Elevation;
            var opened = new List<string>();
            HexNavigation Openable() => new(world.Current.Map.AllObjects, elevation, o => world.Current.Doors.Get(o.Key) is DoorState door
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
                    world.Current.Travel.Arrive(world.Location with { Hex = targets[0] }); placed = true; break;
                }
                // The first closed door along the route: walk next to it, pick it if locked, open it.
                int index = Array.FindIndex(route.Tiles, t => world.Current.Map.AllObjects.Any(o => o.Header.Tile == t && o.Header.Elevation == elevation
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false }));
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
        ExitOption TakeExit(int to)
        {
            var origin = world.Location;
            int[] hexes = Exits(to).Where(e => world.Current.Travel.CanArrive(origin with { Hex = e.Header.Tile })).Select(e => e.Header.Tile).ToArray();
            if (hexes.Length == 0) throw new InvalidOperationException($"No usable exit grid from map {world.CurrentMap} to {to}.");
            Reach($"{world.CurrentMap}→{to} exit", hexes);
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
        ExitOption TakeLadder(int tile)
        {
            var ladder = world.Ladders.Single(o => o.Header.Tile == tile);
            int[] beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(tile, d)).OfType<int>()
                .Where(h => world.Current.Travel.CanArrive(world.Location with { Hex = h })).ToArray();
            Reach($"{world.CurrentMap} ladder {tile}", beside);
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

        Saved("start");
        // Downtown's exit grids (Mall, Trapping Caves, Canyon) and each map's way back.
        foreach (int to in new[] { PrologueWorldMap.Mall, PrologueWorldMap.TrappingCaves, PrologueWorldMap.Canyon })
        {
            var there = ExitArrival(to);
            Leg($"9→{to}", TakeExit(to), there);
            var back = ExitArrival(PrologueWorldMap.Downtown);
            Leg($"{to}→9", TakeExit(PrologueWorldMap.Downtown), back);
        }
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

        // The Toxic Caves are area 23 (marked by Ardin's dialogue): reachable only from the world map, which this slice does not model.
        var toxic = new WorldSession(Load, PrologueWorldMap.CampaignMaps, PrologueWorldMap.ToxicCaves);
        toxic.Current.Travel.Arrive(toxic.Location with { Hex = Load(PrologueWorldMap.ToxicCaves).AllObjects.First(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017
            && o.State.GetValueOrDefault("destinationMap") == TempleTravel.WorldMapDestination && toxic.Current.Travel.CanArrive(toxic.Location with { Hex = o.Header.Tile })).Header.Tile });
        bool toxicWorldClosed = toxic.InspectExit(false).Status == ExitStatus.WorldMap && !toxic.OpenWorldMap(false);
        if (!toxicWorldClosed) throw new InvalidOperationException("The Toxic Caves opened a world map this slice does not model.");

        return new
        {
            Status = "KLAMATH_TRAVEL_OK", Unavailable = unavailable, Legs = legs, LadderRoutes = ladderRoutes, WorldExits = worldExits,
            OnFoot = onFoot, PickedExperience = pickedXp, world.Experience, TemplateDoors = templateDoors, Entrances = entrances, EnteredMaps = world.EnteredMaps, Saves = saves, ToxicCavesWorldMapClosed = toxicWorldClosed,
        };
    }
}
