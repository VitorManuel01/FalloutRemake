using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// An object a verified script took off the map: hidden by set_obj_visibility(obj, 1) (acdog's map_enter_p_proc while
/// GVAR 191 == 0, Nagor leaving the village), or destroyed (kill_critter_type with death frame 0 → CE objectDestroy).
/// </summary>
public sealed record SavedHiddenObject([property: JsonRequired] int Map, [property: JsonRequired] string Key,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Destroyed = false);

/// <summary>
/// PRL-02 what follows refusing Nagor (acnagor Node002a / Node007a set GVAR_ARROYO_DOG 191 = 3):
/// <list type="bullet">
/// <item>acnagor critter_p_proc: with GVAR 191 == 3 Nagor runs to hex 9114; there set_obj_visibility(self, 1) and
/// move_to(self, 5000, 2) take him off the village.</item>
/// <item>argarden map_enter_p_proc, after the herbs: with GVAR 191 == 3 and MVAR 6 == 0 it sets MVAR 6 = 1 and calls
/// Kill_Brat: kill_critter_type(Dog, 0) destroys every visible living dog (CE objectDestroy → _obj_remove runs its
/// destroy_p_proc: acdog sets GVAR 191 = 4 and, on map 35, MVAR 7 = 1); then it creates a Villager (PID 0x01000003), a Tough
/// Lil Gecko and a Spear (PID 7), all without a script, places the boy at 23894 and the gecko at 23491, adds a dog at 23491
/// while MVAR 7 is still 0, turns the gecko to face the boy, puts the spear in the boy and kills the three
/// (kill_critter 62 / 62 / 61).</item>
/// </list>
/// The spans below are checked on the hash-verified programs before any of it runs.
/// </summary>
public static class ArroyoBratProfile
{
    public const int DogGlobal = 191, Refused = 3, DogDead = 4, SceneVariable = 6, DogDeadVariable = 7;
    public const int DogPid = 0x01000009, VillagerPid = 0x01000003, SpearPid = 7, BoyHex = 23894, GeckoHex = 23491;
    public const int NagorExitHex = 9114;
    public const string NagorProgram = "scripts/acnagor.int";
    /// <summary>Kill_Brat's creation order: the boy, the Tough Lil Gecko, then the dog (only while MVAR 7 == 0).</summary>
    public static readonly int[] CreatedPids = { VillagerPid, ArroyoGeckoProfile.ToughPid, DogPid };
    private const int Any = ArroyoHostilityProfile.Any;
    // map_enter_p_proc @3792: if (global_var(191) == 3 && map_var(6) == 0) { set_map_var(6, 1); call Kill_Brat }
    private static readonly (ushort, int?)[] Call =
    {
        (0xC001,3872),(0xC001,191),(0x80C5,null),(0xC001,3),(0x8033,null),(0xC001,6),(0x80C3,null),(0xC001,0),(0x8033,null),(0x803E,null),
        (0x802F,null),(0xC001,6),(0xC001,1),(0x80C4,null),(0xC001,3870),(0x800D,null),(0xC001,0),(0xC001,7),(0x8005,null),(0x801A,null),
    };
    // Kill_Brat @7742 (after its four locals).
    private static readonly (ushort, int?)[] Scene =
    {
        (0xC001,0),(0xC001,0),(0xC001,0),(0xC001,0),(0xC001,16777225),(0xC001,0),(0x80EE,null),(0xC001,16777219),(0xC001,0),(0xC001,0),
        (0xC001,1),(0x8046,null),(0x80B7,null),(0xC001,1),(0x8031,null),(0xC001,16777297),(0xC001,0),(0xC001,0),(0xC001,1),(0x8046,null),
        (0x80B7,null),(0xC001,2),(0x8031,null),(0xC001,7),(0xC001,0),(0xC001,0),(0xC001,1),(0x8046,null),(0x80B7,null),(0xC001,3),
        (0x8031,null),(0xC001,1),(0x8032,null),(0xC001,23894),(0xC001,0),(0x80FF,null),(0x801A,null),(0xC001,2),(0x8032,null),(0xC001,23491),
        (0xC001,0),(0x80FF,null),(0x801A,null),(0xC001,8020),(0xC001,7),(0x80C3,null),(0xC001,0),(0x8033,null),(0x802F,null),(0xC001,16777225),
        (0xC001,0),(0xC001,0),(0xC001,1),(0x8046,null),(0x80B7,null),(0xC001,0),(0x8031,null),(0xC001,0),(0x8032,null),(0xC001,23491),
        (0xC001,0),(0x80FF,null),(0x801A,null),(0xC001,2),(0x8032,null),(0xC001,1000),(0xC001,2),(0x8032,null),(0x80D4,null),(0xC001,1),
        (0x8032,null),(0x80D4,null),(0x814C,null),(0x810C,null),(0xC001,1),(0x8032,null),(0xC001,3),(0x8032,null),(0xC001,1),(0x8116,null),
        (0xC001,0),(0x8032,null),(0xC001,62),(0x80ED,null),(0xC001,1),(0x8032,null),(0xC001,62),(0x80ED,null),(0xC001,2),(0x8032,null),
        (0xC001,61),(0x80ED,null),
    };
    // acdog destroy_p_proc @2976: set_global_var(191, 4); if (cur_map_index == 35) set_map_var(7, 1)
    private static readonly (ushort, int?)[] DogDeath =
    {
        (0xC001,191),(0xC001,4),(0x80C6,null),(0xC001,3022),(0x8101,null),(0xC001,35),(0x8033,null),(0x802F,null),(0xC001,7),(0xC001,1),
        (0x80C4,null),
    };
    // acnagor critter_p_proc @4136: if (global_var(191) == 3) animate_move_obj_to_tile(self, 9114, run);
    // if (tile_num(self) == 9114) { set_obj_visibility(self, 1); move_to(self, 5000, 2) }
    private static readonly (ushort, int?)[] Departure =
    {
        (0xC001,4176),(0xC001,191),(0x80C5,null),(0xC001,3),(0x8033,null),(0x802F,null),(0x80BC,null),(0xC001,9114),(0xC001,1),(0x80CE,null),
        (0xC001,4224),(0x80BC,null),(0x80D4,null),(0xC001,9114),(0x8033,null),(0x802F,null),(0x80BC,null),(0xC001,1),(0x80E3,null),(0x80BC,null),
        (0xC001,5000),(0xC001,2),(0x80B6,null),(0x801A,null),
    };

    /// <summary>Throws unless argarden.int, acdog.int and acnagor.int hold the audited spans (Vanilla's, or RPU's).</summary>
    public static void Verify(IntProgram garden, IntProgram dog, IntProgram nagor)
    {
        if (VerifyRpu(garden, dog, nagor)) return;
        ArgardenHerbProfile.Verify(garden); ArroyoSmokeProfile.Verify(dog);
        if (nagor.Source.Path != NagorProgram) throw new InvalidDataException("Unknown acnagor.int profile.");
        if (garden.Procedures[7] is not { Name: "Kill_Brat", BodyOffset: 7740 } || dog.Procedures[4] is not { Name: "destroy_p_proc", BodyOffset: 2974 }
            || nagor.Procedures.FirstOrDefault(p => p.Name == "critter_p_proc") is not { BodyOffset: < 4136 })
            throw new InvalidDataException("Kill_Brat evidence moved.");
        foreach (var (program, start, span, name) in new[] { (garden, 3792, Call, "argarden map_enter_p_proc"), (garden, 7742, Scene, "argarden Kill_Brat"),
                     (dog, 2976, DogDeath, "acdog destroy_p_proc"), (nagor, 4136, Departure, "acnagor critter_p_proc") })
            if (ArroyoHostilityProfile.Match(program, start, span) == null) throw new InvalidDataException($"{name} evidence changed at {start}.");
    }
    // RPU (rpu.dat, audited from the bytecode): map_enter @1706 the same test and MVAR 6 = 1; Kill_Brat @5682 creates the boy,
    // the Tough Lil Gecko and the spear, places them, adds a dog while MVAR 7 == 0, turns the gecko, gives the spear and
    // kills the three (63 / 63 / 62) — it destroys no dog (acdog's own map_enter hides Smoke while GVAR 191 is 3).
    // acnagor's departure @2166 is Vanilla's (9114, hidden, move_to 5000 elevation 2).
    private static readonly (ushort, int?)[] RpuCall =
    {
        (0xC001,1786),(0xC001,191),(0x80C5,null),(0xC001,3),(0x8033,null),(0xC001,6),(0x80C3,null),(0xC001,0),(0x8033,null),(0x803E,null),
        (0x802F,null),(0xC001,6),(0xC001,1),(0x80C4,null),
    };
    private static readonly (ushort, int?)[] RpuDeparture =
    {
        (0xC001,2206),(0xC001,191),(0x80C5,null),(0xC001,3),(0x8033,null),(0x802F,null),(0x80BC,null),(0xC001,9114),(0xC001,1),(0x80CE,null),
        (0xC001,2254),(0x80BC,null),(0x80D4,null),(0xC001,9114),(0x8033,null),(0x802F,null),(0x80BC,null),(0xC001,1),(0x80E3,null),(0x80BC,null),
        (0xC001,5000),(0xC001,2),(0x80B6,null),
    };
    public static bool VerifyRpu(IntProgram garden, IntProgram dog, IntProgram nagor)
    {
        if (!ArgardenHerbProfile.IsRpu(garden) || !ArroyoSmokeProfile.IsRpu(dog)) return false;
        ArgardenHerbProfile.Verify(garden); ArroyoSmokeProfile.Verify(dog);
        var killBrat = garden.Procedures.First(p => p.Name == "Kill_Brat");
        bool destroysDog = garden.Instructions.Any(i => i.Offset >= killBrat.BodyOffset && i.Opcode == 0x80EE);
        if (nagor.Source.Sha256 != ScriptDialogueProfile.RpuPrograms[NagorProgram].Sha256 || destroysDog
            || ArroyoHostilityProfile.Match(garden, 1706, RpuCall) == null || ArroyoHostilityProfile.Match(nagor, 2166, RpuDeparture) == null)
            throw new InvalidDataException("RPU Kill_Brat evidence changed.");
        return true;
    }
}

public sealed partial class WorldSession
{
    // Objects verified scripts took off the map (value: destroyed rather than hidden).
    private readonly Dictionary<(int Map, string Key), bool> _scriptHidden = new();
    /// <summary>A script hid or destroyed this object (it is projected hidden).</summary>
    public bool ScriptHidden(int map, string key) => _scriptHidden.ContainsKey((map, key));
    public bool ScriptDestroyed(int map, string key) => _scriptHidden.TryGetValue((map, key), out bool destroyed) && destroyed;
    private MapObject ScriptVisibility(int map, MapObject projected) => _scriptHidden.Count != 0 && _scriptHidden.ContainsKey((map, projected.Key))
        ? projected with { Header = projected.Header with { Flags = projected.Header.Flags | HexNavigation.Hidden } } : projected;

    /// <summary>
    /// acnagor critter_p_proc for the current position: with GVAR 191 == 3 Nagor runs to 9114 and, once there, leaves (hidden,
    /// moved to 5000 on elevation 2). He leaves as soon as a path to 9114 exists; the run itself (flag 1, running) is recorded for
    /// the presentation (<see cref="TakeCritterRuns"/>). Returns his key then.
    /// The path is CE's for a biped (unlocked doors do not stop it, <see cref="CritterPathBlocked"/>). A run through a closed
    /// door would open it (_obj_use_door), which is not modelled: such a run is not taken. No supported data needs one (RPU's
    /// 9114 lies past a wall of blocker scenery, Vanilla's route has no door; --arroyo-hostility-report checks both).
    /// </summary>
    public string? UpdateNagorDeparture()
    {
        if (InCombat || _talk != null || ScriptProfile() is not { BratVerified: true } || GlobalValue(ArroyoBratProfile.DogGlobal) != ArroyoBratProfile.Refused) return null;
        var sids = Current.Map.ScriptBindings.Where(b => b.Program.Path == ArroyoBratProfile.NagorProgram
            && ScriptProfile()!.Program(b.Program.Path)?.Source.Sha256 == b.Program.Sha256).Select(b => b.Sid).ToHashSet();
        foreach (MapObject nagor in Current.Map.ObjectLayers.SelectMany(l => l.Objects).Select(o => EffectiveObject(CurrentMap, o))
                     .Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid) && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, o.Key)))
        {
            HexNavigation navigation = Current.Doors.NavigationForNpc(nagor.Header.Elevation, nagor.Key);
            int[]? run = null;
            if (nagor.Header.Tile != ArroyoBratProfile.NagorExitHex
                && (run = OriginalPathfinder.FindPath(nagor.Header.Tile, ArroyoBratProfile.NagorExitHex, CritterPathBlocked(navigation, nagor))) == null) continue;
            if (DoorsOnRun(navigation, nagor.Header.Tile, run).Length != 0) continue;
            _scriptHidden[(CurrentMap, nagor.Key)] = false; _survivors.Remove((CurrentMap, nagor.Key)); TempleRevision++;
            RecordCritterRun(nagor.Key, nagor.Header.Tile, run, running: true, leavesAtEnd: true);
            return nagor.Key;
        }
        return null;
    }

    /// <summary>argarden map_enter_p_proc's Kill_Brat part (after the herbs): GVAR 191 == 3 and MVAR 6 == 0.</summary>
    private void RunKillBratEnter()
    {
        int map = ArgardenHerbProfile.Map;
        if (ScriptProfile() is not { BratVerified: true } || GlobalValue(ArroyoBratProfile.DogGlobal) != ArroyoBratProfile.Refused
            || ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.SceneVariable, map) != 0) return;
        WorldArea garden = _areas[map];
        // kill_critter_type(Dog, 0): the visible living dogs; only Smoke's acdog destroy_p_proc is known (any other script: no scene).
        MapObject[] dogs = garden.Map.ObjectLayers.SelectMany(l => l.Objects).Select(o => EffectiveObject(map, o))
            .Where(o => o.Header.Pid == ArroyoBratProfile.DogPid && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(map, o.Key)).ToArray();
        string? smoke = SmokeKey;
        // RPU's Kill_Brat has no kill_critter_type: no dog is destroyed there.
        if (GardenRpu) dogs = Array.Empty<MapObject>();
        if (dogs.Any(d => d.Key != smoke && (d.Header.Sid != -1 || SpawnedCritter(map, d.Key) == null))) return;
        _scriptMapVars[(map, ArroyoBratProfile.SceneVariable)] = 1;
        foreach (MapObject dog in dogs)
        {
            _scriptHidden[(map, dog.Key)] = true;
            if (dog.Key != smoke) continue;
            _scriptGlobals[ArroyoBratProfile.DogGlobal] = ArroyoBratProfile.DogDead;
            _scriptMapVars[(map, ArroyoBratProfile.DogDeadVariable)] = 1; // cur_map_index == 35
        }
        SavedSpawnedCritter? boy = PlaceSpawnedCritter(map, ArroyoBratProfile.VillagerPid, ArroyoBratProfile.BoyHex, scripted: false);
        SavedSpawnedCritter? gecko = PlaceSpawnedCritter(map, ArroyoGeckoProfile.ToughPid, ArroyoBratProfile.GeckoHex, scripted: false);
        SavedSpawnedCritter? lostDog = ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.DogDeadVariable, map) == 0
            ? PlaceSpawnedCritter(map, ArroyoBratProfile.DogPid, ArroyoBratProfile.GeckoHex, scripted: false) : null;
        // anim(gecko, 1000, rotation_to_tile(tile_num(gecko), tile_num(boy))); add_mult_objs_to_inven(boy, spear, 1)
        if (gecko != null && boy != null) SetSpawnedCritter(gecko with { Rotation = OriginalStraightPath.RotationTo(gecko.Tile, boy.Tile) });
        if (boy != null && ItemPrototype(map, ArroyoBratProfile.SpearPid) is { Type: 0 }) SetSpawnedCritter(boy with { Items = new[] { ArroyoBratProfile.SpearPid } });
        foreach (SavedSpawnedCritter? dead in new[] { lostDog, boy, gecko })
            if (dead != null)
                _defeated[(map, dead.Key)] = new DefeatedCritter(map, dead.Key, dead.Pid, 0, dead.Tile, ByScript: true);
        TempleRevision++;
    }

    /// <summary>
    /// acdog map_enter_p_proc on an actual argarden entry (a destroyed dog stays gone). Vanilla: set_obj_visibility(self,
    /// GVAR 191 == 0). RPU: from day 360 GVAR 191 = 6 unless rescued (5), then destroy_object(self), whose destroy_p_proc
    /// sets GVAR 191 = 4 and MVAR 7 = 1; otherwise hidden while GVAR 191 is 0 or 3.
    /// </summary>
    private void RunSmokeEnter()
    {
        if (CurrentMap != ArroyoSmokeProfile.GardenMap || SmokeKey is not { } smoke || ScriptDestroyed(CurrentMap, smoke)) return;
        int dog = GlobalValue(ArroyoSmokeProfile.DogGlobal);
        if (SmokeRpu && GameTime / 864000 >= ArroyoSmokeProfile.RpuLastDay)
        {
            _scriptHidden[(CurrentMap, smoke)] = true;
            _scriptGlobals[ArroyoSmokeProfile.DogGlobal] = ArroyoBratProfile.DogDead; // 6, then destroy_p_proc's 4
            _scriptMapVars[(CurrentMap, ArroyoBratProfile.DogDeadVariable)] = 1;
            TempleRevision++; return;
        }
        if (dog == 0 || SmokeRpu && dog == ArroyoBratProfile.Refused) _scriptHidden[(CurrentMap, smoke)] = false;
        else _scriptHidden.Remove((CurrentMap, smoke));
    }

    private SavedHiddenObject[]? CaptureHiddenObjects() => _scriptHidden.Count == 0 ? null
        : _scriptHidden.OrderBy(p => p.Key.Map).ThenBy(p => p.Key.Key, StringComparer.Ordinal).Select(p => new SavedHiddenObject(p.Key.Map, p.Key.Key, p.Value)).ToArray();
    /// <summary>
    /// On load (after the variables): every row names a critter of a restored area that a verified script hides — Smoke
    /// (hidden while GVAR 191 was 0 at the last entry, destroyed by Kill_Brat), Nagor gone with GVAR 191 at 3 or later.
    /// A save older than this field that entered argarden before Nagor's quest had its Smoke hidden there.
    /// </summary>
    private void RestoreHiddenObjects(SavedHiddenObject[]? saved)
    {
        _scriptHidden.Clear();
        if (saved == null)
        {
            if (_enteredMaps.Contains(ArroyoSmokeProfile.GardenMap) && GlobalValue(ArroyoSmokeProfile.DogGlobal) == 0 && SmokeKey is { } smoke)
                _scriptHidden[(ArroyoSmokeProfile.GardenMap, smoke)] = false;
            return;
        }
        if (saved.Length > 16) throw new InvalidDataException("Checkpoint hidden objects are malformed.");
        foreach (SavedHiddenObject row in saved)
        {
            if (row?.Key == null || !_areas.TryGetValue(row.Map, out WorldArea? area) || _scriptHidden.ContainsKey((row.Map, row.Key))
                || area.Map.ObjectLayers.SelectMany(l => l.Objects).FirstOrDefault(o => o.Key == row.Key) is not { } source || source.Header.Pid >> 24 != 1)
                throw new InvalidDataException("Checkpoint hidden object is unknown.");
            int dog = GlobalValue(ArroyoBratProfile.DogGlobal);
            bool smoke = row.Map == ArroyoSmokeProfile.GardenMap && row.Key == SmokeKey;
            bool nagor = !row.Destroyed && ScriptProfile() is { BratVerified: true } && dog >= ArroyoBratProfile.Refused
                && area.Map.ScriptBindings.Any(b => b.Sid == source.Header.Sid && b.Program.Path == ArroyoBratProfile.NagorProgram);
            bool valid = smoke && (row.Destroyed ? ScriptProfile() is { BratVerified: true } && dog == ArroyoBratProfile.DogDead : true) || nagor;
            if (!valid) throw new InvalidDataException("Checkpoint hidden object does not match a verified script.");
            _scriptHidden[(row.Map, row.Key)] = row.Destroyed;
        }
    }
}
