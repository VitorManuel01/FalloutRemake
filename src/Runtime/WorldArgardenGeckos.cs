using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// A critter an argarden script created: where it was placed and whether the dude provoked it (acgecko LVAR 0). Make_Geckos
/// creates them with SID 200; Kill_Brat's (<see cref="ArroyoBratProfile"/>) have no script (<see cref="Unscripted"/>), a
/// facing set by anim(…, 1000, …) and are killed at once. <see cref="Items"/> are the PIDs a script put in its inventory, one
/// unit each (Kill_Brat's spear, acgecko's pelt with Gecko Skinning), looted from the corpse.
/// </summary>
public sealed record SavedSpawnedCritter([property: JsonRequired] int Map, [property: JsonRequired] string Key, [property: JsonRequired] int Pid,
    [property: JsonRequired] int Tile, bool Provoked = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unscripted = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Rotation = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Items = null,
    // Its script's own local variables once a script run changed them (the pen's kcdunbra description); absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Locals = null);

/// <summary>
/// PRL-02 argarden geckos. argarden.int Make_Geckos creates Little Geckos (PID 0x01000050) and Tough Lil Geckos (0x01000051)
/// with SID 200, scripts.lst's ACGecko.int. Its start sets OBJECT_TEAM_NUM (trait 6) = 49 (TEAM_ARROYO_GECKO) and
/// OBJECT_AI_PACKET (trait 5) = 39 ([Wimpy Gecko]); critter_p_proc rolls random(0,20)==1 to schedule a 5s timed_event walk
/// of random(3,6) hexes, attacks the dude on sight for a Tough Lil Gecko and, for either, once LVAR 0 is 1 (damage_p_proc
/// sets it when the dude hurts it); destroy_p_proc lowers MVAR 1 / MVAR 2 and, with Gecko Skinning (perk 73), puts a pelt (PID 276) in the corpse.
/// </summary>
public static class ArroyoGeckoProfile
{
    public const string Program = "scripts/acgecko.int";
    public const string Hash = "1373D3C7B2CF5A9E3B92924BE721AC1BDE388231D0074E4F59A60803210D5DF3";
    public const int Size = 3256, Sid = 200, LittlePid = 0x01000050, ToughPid = 0x01000051, LittleCounter = 1, ToughCounter = 2, Team = 49, Packet = 39;
    public const int SkinningPerk = 73, PeltPid = 276;
    private static readonly (ushort, int?)[] Attack =
        { (0x80BF, null), (0xC001, 0), (0xC001, 1), (0xC001, 0), (0xC001, 0), (0xC001, 30000), (0xC001, 0), (0xC001, 0), (0x80D0, null) };
    private static (ushort, int?)[] Create(int pid) => new (ushort, int?)[] { (0xC001, pid), (0xC001, 0), (0xC001, 0), (0xC001, Sid), (0x80B7, null) };
    private static void Span(IntProgram program, int start, (ushort, int?)[] expected, string name)
    {
        if (ArroyoHostilityProfile.Match(program, start, expected) == null) throw new InvalidDataException($"{name} evidence changed at {start}.");
    }
    /// <summary>Checks argarden's Make_Geckos and acgecko's procedures this subset follows.</summary>
    public const string RpuHash = "382FB0169FDAA5C401D3A25F78F8A1E40E05EA17A7E322ECD18316B0EED149BF";
    public const int RpuSize = 1274;
    /// <summary>
    /// RPU's acgecko.int keeps the subset's rules (start: team 49, AI packet 39 [Wimpy Gecko]; a Tough Lil Gecko attacks on
    /// sight, either once LVAR 0 is 1; damage_p_proc from the dude sets it; destroy_p_proc lowers MVAR 1 / 2 and leaves the
    /// pelt with perk 73), read from its bytecode; argarden's RPU Make_Geckos creates them with the same SID 200.
    /// </summary>
    private static void VerifyRpu(IntProgram garden, IntProgram gecko)
    {
        if (gecko.Source is not { Path: Program, Size: RpuSize, Sha256: RpuHash }
            || !gecko.Procedures.Select(p => p.Name).Skip(1).SequenceEqual(new[] { "start", "critter_p_proc", "timed_event_p_proc", "destroy_p_proc", "combat_p_proc", "damage_p_proc" })
            || ArroyoHostilityProfile.Match(gecko, gecko.Procedures[1].BodyOffset, new (ushort, int?)[] { (0x802B, null), (0x80BC, null), (0xC001, 1), (0xC001, 6), (0xC001, Team),
                   (0x8102, null), (0x801A, null), (0x80BC, null), (0xC001, 1), (0xC001, 5), (0xC001, Packet), (0x8102, null), (0x801A, null) }) == null)
            throw new InvalidDataException("RPU acgecko.int evidence changed.");
    }
    public static void Verify(IntProgram garden, IntProgram gecko)
    {
        ArgardenHerbProfile.Verify(garden);
        if (ArgardenHerbProfile.IsRpu(garden)) { VerifyRpu(garden, gecko); return; }
        if (gecko.Source is not { Path: Program, Size: Size, Sha256: Hash }) throw new InvalidDataException("Unknown acgecko.int profile.");
        if (garden.Procedures[5] is not { Name: "Make_Geckos", BodyOffset: 4826 }) throw new InvalidDataException("argarden.int Make_Geckos moved.");
        Span(garden, 4864, new (ushort, int?)[] { (0xC001, 5354), (0xC001, 1), (0x80C3, null), (0xC001, 4), (0x8037, null), (0x802F, null), (0xC001, 4), (0xC001, 7), (0x80B4, null) }, "Make_Geckos");
        Span(garden, 5138, Create(LittlePid), "Make_Geckos");
        Span(garden, 5196, new (ushort, int?)[] { (0xC001, 5), (0x80C3, null), (0xC001, 0), (0xC001, 5), (0x80B4, null), (0xC001, 0), (0xC001, 10), (0x80B4, null), (0x80D5, null) }, "Make_Geckos");
        Span(garden, 5250, new (ushort, int?)[] { (0xC001, 1), (0xC001, 1), (0x80C3, null), (0xC001, 1), (0x8039, null), (0x80C4, null), (0xC001, 4), (0x8032, null),
            (0xC001, 5), (0x8032, null), (0xC001, 0), (0x80FF, null) }, "Make_Geckos");
        Span(garden, 5354, new (ushort, int?)[] { (0xC001, 5862), (0xC001, 1), (0x80C3, null), (0xC001, 4), (0x8036, null), (0xC001, 1), (0x80C3, null), (0xC001, 7),
            (0x8037, null), (0x803E, null), (0x802F, null), (0xC001, 0), (0xC001, 7), (0xC001, 4), (0x803A, null), (0x80B4, null) }, "Make_Geckos");
        Span(garden, 5654, Create(LittlePid), "Make_Geckos");
        Span(garden, 5876, new (ushort, int?)[] { (0xC001, 6366), (0xC001, 2), (0x80C3, null), (0xC001, 1), (0x8037, null), (0x802F, null), (0xC001, 1), (0xC001, 1), (0x80B4, null) }, "Make_Geckos");
        Span(garden, 6150, Create(ToughPid), "Make_Geckos");
        Span(garden, 6366, new (ushort, int?)[] { (0xC001, 6874), (0xC001, 2), (0x80C3, null), (0xC001, 1), (0x8036, null), (0xC001, 2), (0x80C3, null), (0xC001, 3),
            (0x8037, null), (0x803E, null), (0x802F, null), (0xC001, 0), (0xC001, 3), (0xC001, 1), (0x803A, null), (0x80B4, null) }, "Make_Geckos");
        Span(garden, 6666, Create(ToughPid), "Make_Geckos");
        Span(gecko, 2382, new (ushort, int?)[] { (0x802B, null), (0x80BC, null), (0xC001, 1), (0xC001, 6), (0xC001, Team), (0x8102, null), (0x801A, null),
            (0x80BC, null), (0xC001, 1), (0xC001, 5), (0xC001, Packet), (0x8102, null), (0x801A, null) }, "acgecko start");
        Span(gecko, 2538, new (ushort, int?)[] { (0xC001, 2612), (0x80BC, null), (0x8100, null), (0xC001, ToughPid), (0x8033, null), (0x80BC, null), (0x80BF, null),
            (0x80DC, null), (0x803E, null), (0x802F, null) }.Concat(Attack).Concat(new (ushort, int?)[] { (0xC001, 2682), (0xC001, 0), (0x80C1, null), (0xC001, 1),
            (0x8033, null), (0x802F, null) }).Concat(Attack).ToArray(), "acgecko critter_p_proc");
        Span(gecko, 3202, new (ushort, int?)[] { (0x802B, null), (0xC001, 3232), (0x80BD, null), (0x80BF, null), (0x8033, null), (0x802F, null), (0xC001, 0), (0xC001, 1), (0x80C2, null) },
            "acgecko damage_p_proc");
        Span(gecko, 2808, new (ushort, int?)[] { (0x802B, null), (0xC001, 0), (0xC001, 2868), (0x80BC, null), (0x8100, null), (0xC001, LittlePid), (0x8033, null), (0x802F, null),
            (0xC001, LittleCounter), (0xC001, LittleCounter), (0x80C3, null), (0xC001, 1), (0x803A, null), (0x80C4, null), (0xC001, 2912), (0x8004, null),
            (0xC001, 2912), (0x80BC, null), (0x8100, null), (0xC001, ToughPid), (0x8033, null), (0x802F, null), (0xC001, ToughCounter), (0xC001, ToughCounter),
            (0x80C3, null), (0xC001, 1), (0x803A, null), (0x80C4, null) }, "acgecko destroy_p_proc");
        // if (has_trait(TRAIT_PERK, dude_obj, PERK_gecko_skinning)) add_obj_to_inven(self_obj, create_object_sid(276, 0, 0, -1))
        Span(gecko, 2912, new (ushort, int?)[] { (0xC001,2984),(0xC001,0),(0x80BF,null),(0xC001,SkinningPerk),(0x80F3,null),(0x802F,null),(0xC001,PeltPid),(0xC001,0),(0xC001,0),(0xC001,1),
            (0x8046,null),(0x80B7,null),(0xC001,0),(0x8031,null),(0x80BC,null),(0xC001,0),(0x8032,null),(0x80D8,null) }, "acgecko destroy_p_proc pelt");
    }
}

public sealed partial class WorldSession
{
    private readonly List<SavedSpawnedCritter> _spawnedCritters = new();
    // Each area's MAP as read, before spawned critters were added to its elevation-0 layer.
    private readonly Dictionary<int, MapDocument> _unspawnedMaps = new();
    public IReadOnlyList<SavedSpawnedCritter> SpawnedCritters => _spawnedCritters;

    private SavedSpawnedCritter? SpawnedCritter(int map, string key) => _spawnedCritters.FirstOrDefault(c => c.Map == map && c.Key == key);
    internal static string SpawnedKeyPrefix(int map) => $"spawn:{map}:critter:";
    private void SetSpawnedCritter(SavedSpawnedCritter critter)
    {
        int index = _spawnedCritters.FindIndex(c => c.Map == critter.Map && c.Key == critter.Key);
        if (index < 0) throw new InvalidOperationException("Unknown spawned critter.");
        SavedSpawnedCritter before = _spawnedCritters[index];
        _spawnedCritters[index] = critter; TempleRevision++;
        // A provoked gecko changes no MAP object; a facing or a created item does.
        if (!ReferenceEquals(before.Items, critter.Items) || before.Rotation != critter.Rotation) InstallSpawnedCritters(critter.Map);
    }
    private Prototype? CritterPrototype(int map, int pid) =>
        (_unspawnedMaps.TryGetValue(map, out var original) ? original : _areas.TryGetValue(map, out var area) ? area.Map : null)?.Prototypes.FirstOrDefault(p => p.Pid == pid)
        ?? (pid >> 24 == 1 ? RuntimePrototype(pid) : null);

    /// <summary>
    /// A created critter as a MAP object: its PRO's FID and flags, its facing, no script slot of the MAP (its rules are code);
    /// the items a script put in it are its inventory (keys <c>{critter}:item:N</c>).
    /// </summary>
    private MapObject SpawnedObject(SavedSpawnedCritter critter, Prototype proto, int id)
    {
        int flags = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(proto.RawBytes.AsSpan(20, 4));
        var header = new ObjectHeader(id, critter.Tile, 0, 0, 0, 0, 0, critter.Rotation, proto.Fid, flags & ~HexNavigation.Hidden, 0, critter.Pid, -1, 0, 0, 0, -1, -1);
        var state = RustledBrahmin(critter) ? new Dictionary<string, int> { ["team"] = KlamathGrazing.RustledBrahminTeam }
            : critter.Unscripted ? new Dictionary<string, int>() : new Dictionary<string, int> { ["team"] = ArroyoGeckoProfile.Team, ["aiPacket"] = ArroyoGeckoProfile.Packet };
        var items = (critter.Items ?? Array.Empty<int>()).Select((pid, i) => ItemPrototype(critter.Map, pid) is { } item
            ? new InventoryEntry(-1, 1, SpawnedItem($"{critter.Key}:item:{i + 1}", critter.Map, item))
            : throw new InvalidDataException($"Spawned critter item PID {pid} has no prototype.")).ToArray();
        return new MapObject(critter.Key, -1, 0, 0, -1, header, items.Length, items.Length, 0, null, state, items);
    }

    /// <summary>Rebuilds the area's MAP: the one read plus the critters scripts created there (combat, sight and the view read it).</summary>
    private void InstallSpawnedCritters(int map)
    {
        if (!_areas.TryGetValue(map, out var area)) return;
        if (!_unspawnedMaps.TryGetValue(map, out var original)) _unspawnedMaps[map] = original = area.Map;
        var spawns = _spawnedCritters.Where(c => c.Map == map).ToArray();
        if (spawns.Length == 0)
        {
            if (!ReferenceEquals(area.Map, original)) _areas[map] = area with { Map = original };
            area.Items.InstallSpawnedBodies(SpawnedKeyPrefix(map), Array.Empty<MapObject>(), Array.Empty<Prototype>());
            return;
        }
        var protos = spawns.Select(c => c.Pid).Distinct().Where(pid => original.Prototypes.All(p => p.Pid != pid))
            .Select(pid => CritterPrototype(map, pid) ?? throw new InvalidDataException($"Spawned critter PID {pid:X8} has no prototype.")).ToArray();
        var all = original.Prototypes.Concat(protos).ToArray();
        int id = original.AllObjects.Select(o => o.Header.Id).DefaultIfEmpty(0).Max();
        var created = spawns.Select(c => SpawnedObject(c, all.First(p => p.Pid == c.Pid), ++id)).ToArray();
        var layers = original.ObjectLayers.Select(l => l.Elevation != 0 ? l : l with { Objects = l.Objects.Concat(created).ToArray() }).ToArray();
        _areas[map] = area with { Map = original with { ObjectLayers = layers, Prototypes = all } };
        // Their created items can be looted from the corpses, as a MAP critter's inventory is.
        area.Items.InstallSpawnedBodies(SpawnedKeyPrefix(map), created.Where(o => o.Inventory.Length != 0),
            created.SelectMany(o => o.Inventory).Select(e => ItemPrototype(map, e.Object.Header.Pid)!).DistinctBy(p => p.Pid));
        TempleRevision++;
    }
    private void ResetSpawnedCritters()
    {
        _spawnedCritters.Clear();
        foreach (var (map, original) in _unspawnedMaps)
            if (_areas.TryGetValue(map, out var area))
            {
                _areas[map] = area with { Map = original };
                area.Items.InstallSpawnedBodies(SpawnedKeyPrefix(map), Array.Empty<MapObject>(), Array.Empty<Prototype>());
            }
        _unspawnedMaps.Clear();
    }

    /// <summary>
    /// critter_attempt_placement(obj, tile, 0) as CE's _obj_attempt_placement(radius 1): a free hex is kept; for a blocked
    /// one its search loop runs to distance 6 each time (it never stops early), so the result is the first direction whose
    /// hex 6 away is free and reachable for the dude, else direction 5's.
    /// </summary>
    private SavedSpawnedCritter? PlaceSpawnedCritter(int map, int pid, int tile, bool scripted = true)
    {
        if (CritterPrototype(map, pid) == null || !HexNavigation.Valid(tile)) return null;
        var area = _areas[map];
        HexNavigation navigation = area.Doors.Navigation(0);
        var taken = area.Map.ObjectLayers.Where(l => l.Elevation == 0).SelectMany(l => l.Objects).Select(o => EffectiveObject(map, o))
            .Where(o => o.Header.Pid >> 24 == 1 && !IsDefeated(map, o.Key) && (o.Header.Flags & HexNavigation.NoBlock) == 0).Select(o => o.Header.Tile).ToHashSet();
        bool Blocked(int hex) => !navigation.Walkable(hex) || taken.Contains(hex);
        if (Blocked(tile))
        {
            int dude = Location.Hex;
            int? found = Enumerable.Range(0, 6).Select(r => ArgardenHerbProfile.TileInDirection(tile, r, 6)).Cast<int?>()
                .FirstOrDefault(h => !Blocked(h!.Value) && navigation.FindRoute(dude, h.Value).Status is RouteStatus.Ready or RouteStatus.AlreadyThere);
            tile = found ?? ArgardenHerbProfile.TileInDirection(tile, 5, 6);
        }
        int next = _spawnedCritters.Count(c => c.Map == map) + 1;
        var spawned = new SavedSpawnedCritter(map, SpawnedKeyPrefix(map) + next, pid, tile, Unscripted: !scripted);
        _spawnedCritters.Add(spawned);
        InstallSpawnedCritters(map);
        return spawned;
    }

    /// <summary>
    /// acgecko destroy_p_proc: the dead gecko leaves its Make_Geckos count (MVAR 1 or 2); with Gecko Skinning (perk 73) the
    /// dude finds a Gecko Pelt (PID 276) in its corpse. Kill_Brat's gecko has no script.
    /// </summary>
    private void RunGeckoDeath(int map, string key)
    {
        if (SpawnedCritter(map, key) is not { Unscripted: false } gecko) return;
        int counter = gecko.Pid == ArroyoGeckoProfile.LittlePid ? ArroyoGeckoProfile.LittleCounter : ArroyoGeckoProfile.ToughCounter;
        _scriptMapVars[(map, counter)] = ScriptVariable(IntVariableScope.Map, counter, map) - 1;
        TempleRevision++;
        if (Sheet.Perks.Has(Perk.GeckoSkinning) && ItemPrototype(map, ArroyoGeckoProfile.PeltPid) is { Type: 0 })
            SetSpawnedCritter(gecko with { Items = (gecko.Items ?? Array.Empty<int>()).Append(ArroyoGeckoProfile.PeltPid).ToArray() });
    }

    private SavedSpawnedCritter[]? CaptureSpawnedCritters() => _spawnedCritters.Count == 0 ? null : _spawnedCritters.ToArray();
    /// <summary>On load (before the corpses): every spawned critter is a known gecko on a valid hex of a restored area, keys in order.</summary>
    private void RestoreSpawnedCritters(SavedSpawnedCritter[]? saved)
    {
        if (saved == null) return;
        if (saved.Length > 64 || saved.Any(c => c?.Key == null)) throw new InvalidDataException("Checkpoint spawned critters are malformed.");
        foreach (int map in saved.Select(c => c.Map).Distinct())
        {
            var rows = saved.Where(c => c.Map == map).ToArray();
            // KLA-001 slice 25: the rustled herd kladwtwn created in Downtown's pen.
            if (map == PrologueWorldMap.Downtown) { ValidateRustledHerd(rows); continue; }
            if (ScriptProfile() is not { GeckosVerified: true })
                throw new InvalidDataException("Checkpoint spawned critters need the verified gecko profile.");
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].Key != SpawnedKeyPrefix(map) + (i + 1) || rows[i].Rotation is < 0 or > 5
                    || (rows[i].Unscripted ? !ArroyoBratProfile.CreatedPids.Contains(rows[i].Pid)
                        : rows[i].Pid is not (ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid) || rows[i].Rotation != 0)
                    || !SpawnedItemsValid(rows[i]) || rows[i].Locals != null
                    || map != ArgardenHerbProfile.Map || !_areas.ContainsKey(map) || !HexNavigation.Valid(rows[i].Tile) || CritterPrototype(map, rows[i].Pid) == null)
                    throw new InvalidDataException("Checkpoint spawned critter is invalid.");
            // Kill_Brat ran once (MVAR 6): its boy, Tough Lil Gecko and, while MVAR 7 was 0, a dog, created in that order.
            var scene = rows.Where(r => r.Unscripted).ToArray();
            if (scene.Length != 0 && (ScriptProfile() is not { BratVerified: true } || ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.SceneVariable, map) != 1
                || scene.Length < 2 || !scene.Select(r => r.Pid).SequenceEqual(ArroyoBratProfile.CreatedPids.Take(scene.Length))
                || Array.IndexOf(rows, scene[^1]) - Array.IndexOf(rows, scene[0]) != scene.Length - 1))
                throw new InvalidDataException("Checkpoint Kill_Brat critters are invalid.");
        }
        _spawnedCritters.AddRange(saved);
        foreach (int map in saved.Select(c => c.Map).Distinct()) InstallSpawnedCritters(map);
    }
    // Kill_Brat's spear in the boy; acgecko's pelt in a Make_Geckos gecko (checked against its death and the perk later).
    private static bool SpawnedItemsValid(SavedSpawnedCritter c) => c.Items == null
        || c.Unscripted && c.Pid == ArroyoBratProfile.VillagerPid && c.Items.SequenceEqual(new[] { ArroyoBratProfile.SpearPid })
        || !c.Unscripted && c.Items.SequenceEqual(new[] { ArroyoGeckoProfile.PeltPid });
    /// <summary>
    /// On load (after the corpses): Make_Geckos's MVAR 1 / MVAR 2 count the geckos still alive; Kill_Brat's critters lie dead
    /// (killed by the script, no XP); a pelt lies only in a dead gecko of a dude with Gecko Skinning.
    /// </summary>
    private void ValidateGeckoCounts()
    {
        // Downtown's created critters are the rustled herd (ValidateRustledHerd), alive or killed in combat.
        foreach (int map in _spawnedCritters.Select(c => c.Map).Distinct().Where(m => m != PrologueWorldMap.Downtown))
            foreach (var (pid, counter) in new[] { (ArroyoGeckoProfile.LittlePid, ArroyoGeckoProfile.LittleCounter), (ArroyoGeckoProfile.ToughPid, ArroyoGeckoProfile.ToughCounter) })
                if (ScriptVariable(IntVariableScope.Map, counter, map) != _spawnedCritters.Count(c => c.Map == map && !c.Unscripted && c.Pid == pid && !IsDefeated(map, c.Key)))
                    throw new InvalidDataException("Checkpoint gecko counters differ from the geckos alive.");
        foreach (var c in _spawnedCritters.Where(c => !RustledBrahmin(c)))
            if (c.Unscripted !=(_defeated.GetValueOrDefault((c.Map, c.Key))?.ByScript == true)
                || !c.Unscripted && c.Items != null && (!IsDefeated(c.Map, c.Key) || !Sheet.Perks.Has(Perk.GeckoSkinning)))
                throw new InvalidDataException("Checkpoint script-created critter state is invalid.");
    }
}
