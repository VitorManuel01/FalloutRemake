using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// PRL-01/PRL-02 on the installed data: a live WorldSession crosses every real exit grid between the five prologue maps
/// (arriving on walkable hexes), reports arbridge's world-map exit, survives a save/load, and runs the hash-verified
/// well and Jordan quests. Nothing is written to disk.
/// </summary>
public static class PrologueTravelReport
{
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        ArroyoQuestProfile Quests(MapDocument map) => ArroyoQuestProfile.Create(map, data.Read);
        var world = new WorldSession(Load, ArroyoPrologue.Maps, 4, questProfile: Quests);
        var legs = new List<object>();
        ExitOption Cross(int to)
        {
            int from = world.CurrentMap;
            MapObject exit = world.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
                .Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017 && o.Header.Elevation == world.Location.Elevation
                    && o.State.GetValueOrDefault("destinationMap", int.MinValue) == to && world.Current.Doors.Navigation(o.Header.Elevation).Walkable(o.Header.Tile))
                .OrderBy(o => o.Header.Tile).FirstOrDefault() ?? throw new InvalidDataException($"No walkable exit {from} -> {to}.");
            world.Current.Travel.Arrive(new(from, exit.Header.Elevation, exit.Header.Tile, 0));
            ExitOption option = world.UseExit(false);
            legs.Add(new { From = from, To = to, ExitHex = exit.Header.Tile, option.Status, Arrival = world.Location });
            if (to >= 0 && (option.Status != ExitStatus.Ready || world.CurrentMap != to)) throw new InvalidDataException($"Exit {from} -> {to} failed: {option.Status}.");
            return option;
        }
        foreach (int to in new[] { 35, 4, 5 }) Cross(to);
        ExitOption worldMap = Cross(TempleTravel.WorldMapDestination);
        if (worldMap.Status != ExitStatus.WorldMap || world.CurrentMap != 5) throw new InvalidDataException("arbridge world-map exit was not reported.");
        foreach (int to in new[] { 4, 126, 3, 126, 4 }) Cross(to);
        int[] entered = world.EnteredMaps;
        if (!entered.SequenceEqual(new[] { 3, 4, 5, 35, 126 })) throw new InvalidDataException("Prologue entry history incomplete.");

        // The well (aswell) next to the dude, then Jordan, on the verified profile.
        MapDocument village = world.Current.Map;
        var wellBinding = village.ScriptBindings.Single(b => b.Program.Path == ArroyoQuestProfile.WellProgram);
        MapObject well = village.AllObjects.Single(o => o.Header.Sid == wellBinding.Sid);
        var nav = world.Current.Doors.Navigation(well.Header.Elevation);
        int near = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(well.Header.Tile, d)).OfType<int>().First(nav.Walkable);
        world.Current.Travel.Arrive(new(4, well.Header.Elevation, near, 0));
        int xp = world.Experience;
        var repair = world.UseSkillOn(CharacterSkill.Repair, well.Key, false);
        if (repair.Status != PrologueSkillUseStatus.Ready || world.Experience != xp + 100) throw new InvalidDataException($"Well repair failed: {repair.Status}.");
        int melee = world.Sheet.Skill(CharacterSkill.MeleeWeapons);
        var training = world.TrainWithJordan(false);
        var restored = WorldSession.Restore(Load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 4, questProfile: Quests);
        if (!restored.WellRepaired || restored.Experience != world.Experience || restored.JordanTrained != world.JordanTrained
            || restored.Sheet.Skill(CharacterSkill.MeleeWeapons) != world.Sheet.Skill(CharacterSkill.MeleeWeapons) || !restored.EnteredMaps.SequenceEqual(entered))
            throw new InvalidDataException("Prologue save/load lost travel or quest state.");
        return new
        {
            Status = "PROLOGUE_TRAVEL_OK", Maps = ArroyoPrologue.Maps, Entered = entered, Legs = legs,
            Well = new { well.Key, well.Header.Tile, Near = near, repair.Status, repair.Experience },
            Jordan = new { Status = training, MeleeBefore = melee, MeleeAfter = world.Sheet.Skill(CharacterSkill.MeleeWeapons), world.GameTime },
            Restored = new { restored.CurrentMap, restored.Experience, restored.WellRepaired, restored.JordanTrained },
        };
    }
}
