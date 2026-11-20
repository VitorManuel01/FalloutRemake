using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>An argarden gecko Make_Geckos created: where it was placed and whether the dude provoked it (acgecko LVAR 0).</summary>
public sealed record SavedSpawnedCritter([property: JsonRequired] int Map, [property: JsonRequired] string Key, [property: JsonRequired] int Pid,
    [property: JsonRequired] int Tile, bool Provoked = false);

/// <summary>
/// PRL-02 argarden geckos. argarden.int Make_Geckos creates Little Geckos (PID 0x01000050) and Tough Lil Geckos (0x01000051)
/// with SID 200, scripts.lst's ACGecko.int (vanilla hash). Its start sets AI packet 49 and team 39; critter_p_proc attacks the
/// dude on sight for a Tough Lil Gecko and, for either, once LVAR 0 is 1 (damage_p_proc sets it when the dude hurts it);
/// destroy_p_proc lowers MVAR 1 / MVAR 2 and, with the Gecko Skinning perk (73), puts a pelt (PID 276) in the corpse —
/// that pelt is outside this subset. Its timed random walk and combat_p_proc float lines are presentation only.
/// </summary>
public static class ArroyoGeckoProfile
{
    public const string Program = "scripts/acgecko.int";
    public const string Hash = "1373D3C7B2CF5A9E3B92924BE721AC1BDE388231D0074E4F59A60803210D5DF3";
    public const int Size = 3256, Sid = 200, LittlePid = 0x01000050, ToughPid = 0x01000051, LittleCounter = 1, ToughCounter = 2, Packet = 49, Team = 39;
    public const int SkinningPerk = 73, PeltPid = 276;
    private static readonly (ushort, int?)[] Attack =
        { (0x80BF, null), (0xC001, 0), (0xC001, 1), (0xC001, 0), (0xC001, 0), (0xC001, 30000), (0xC001, 0), (0xC001, 0), (0x80D0, null) };
    private static (ushort, int?)[] Create(int pid) => new (ushort, int?)[] { (0xC001, pid), (0xC001, 0), (0xC001, 0), (0xC001, Sid), (0x80B7, null) };
    private static void Span(IntProgram program, int start, (ushort, int?)[] expected, string name)
    {
        if (ArroyoHostilityProfile.Match(program, start, expected) == null) throw new InvalidDataException($"{name} evidence changed at {start}.");
    }
    /// <summary>Checks argarden's Make_Geckos and acgecko's procedures this subset follows.</summary>
    public static void Verify(IntProgram garden, IntProgram gecko)
    {
        ArgardenHerbProfile.Verify(garden);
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
        Span(gecko, 2382, new (ushort, int?)[] { (0x802B, null), (0x80BC, null), (0xC001, 1), (0xC001, 6), (0xC001, Packet), (0x8102, null), (0x801A, null),
            (0x80BC, null), (0xC001, 1), (0xC001, 5), (0xC001, Team), (0x8102, null), (0x801A, null) }, "acgecko start");
        Span(gecko, 2538, new (ushort, int?)[] { (0xC001, 2612), (0x80BC, null), (0x8100, null), (0xC001, ToughPid), (0x8033, null), (0x80BC, null), (0x80BF, null),
            (0x80DC, null), (0x803E, null), (0x802F, null) }.Concat(Attack).Concat(new (ushort, int?)[] { (0xC001, 2682), (0xC001, 0), (0x80C1, null), (0xC001, 1),
            (0x8033, null), (0x802F, null) }).Concat(Attack).ToArray(), "acgecko critter_p_proc");
        Span(gecko, 3202, new (ushort, int?)[] { (0x802B, null), (0xC001, 3232), (0x80BD, null), (0x80BF, null), (0x8033, null), (0x802F, null), (0xC001, 0), (0xC001, 1), (0x80C2, null) },
            "acgecko damage_p_proc");
        Span(gecko, 2808, new (ushort, int?)[] { (0x802B, null), (0xC001, 0), (0xC001, 2868), (0x80BC, null), (0x8100, null), (0xC001, LittlePid), (0x8033, null), (0x802F, null),
            (0xC001, LittleCounter), (0xC001, LittleCounter), (0x80C3, null), (0xC001, 1), (0x803A, null), (0x80C4, null), (0xC001, 2912), (0x8004, null),
            (0xC001, 2912), (0x80BC, null), (0x8100, null), (0xC001, ToughPid), (0x8033, null), (0x802F, null), (0xC001, ToughCounter), (0xC001, ToughCounter),
            (0x80C3, null), (0xC001, 1), (0x803A, null), (0x80C4, null) }, "acgecko destroy_p_proc");
    }
}

public sealed partial class WorldSession
{
    private readonly List<SavedSpawnedCritter> _spawnedCritters = new();
    // Each area's MAP as read, before spawned critters were added to its elevation-0 layer.
    private readonly Dictionary<int, MapDocument> _unspawnedMaps = new();
    public IReadOnlyList<SavedSpawnedCritter> SpawnedCritters => _spawnedCritters;

    private SavedSpawnedCritter? SpawnedCritter(int map, string key) => _spawnedCritters.FirstOrDefault(c => c.Map == map && c.Key == key);
    private void SetSpawnedCritter(SavedSpawnedCritter critter)
    {
        int index = _spawnedCritters.FindIndex(c => c.Map == critter.Map && c.Key == critter.Key);
        if (index < 0) throw new InvalidOperationException("Unknown spawned critter.");
        _spawnedCritters[index] = critter; TempleRevision++;
    }
    private Prototype? CritterPrototype(int map, int pid) =>
        (_unspawnedMaps.TryGetValue(map, out var original) ? original : _areas.TryGetValue(map, out var area) ? area.Map : null)?.Prototypes.FirstOrDefault(p => p.Pid == pid)
        ?? (pid >> 24 == 1 ? RuntimePrototype(pid) : null);

    /// <summary>A created critter as a MAP object: its PRO's FID and flags, rotation 0, no script slot of the MAP (its rules are code).</summary>
    private static MapObject SpawnedObject(SavedSpawnedCritter critter, Prototype proto, int id)
    {
        int flags = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(proto.RawBytes.AsSpan(20, 4));
        var header = new ObjectHeader(id, critter.Tile, 0, 0, 0, 0, 0, 0, proto.Fid, flags & ~HexNavigation.Hidden, 0, critter.Pid, -1, 0, 0, 0, -1, -1);
        var state = new Dictionary<string, int> { ["team"] = ArroyoGeckoProfile.Team, ["aiPacket"] = ArroyoGeckoProfile.Packet };
        return new MapObject(critter.Key, -1, 0, 0, -1, header, 0, 0, 0, null, state, Array.Empty<InventoryEntry>());
    }

    /// <summary>Rebuilds the area's MAP: the one read plus the critters scripts created there (combat, sight and the view read it).</summary>
    private void InstallSpawnedCritters(int map)
    {
        if (!_areas.TryGetValue(map, out var area)) return;
        if (!_unspawnedMaps.TryGetValue(map, out var original)) _unspawnedMaps[map] = original = area.Map;
        var spawns = _spawnedCritters.Where(c => c.Map == map).ToArray();
        if (spawns.Length == 0) { if (!ReferenceEquals(area.Map, original)) _areas[map] = area with { Map = original }; return; }
        var protos = spawns.Select(c => c.Pid).Distinct().Where(pid => original.Prototypes.All(p => p.Pid != pid))
            .Select(pid => CritterPrototype(map, pid) ?? throw new InvalidDataException($"Spawned critter PID {pid:X8} has no prototype.")).ToArray();
        var all = original.Prototypes.Concat(protos).ToArray();
        int id = original.AllObjects.Select(o => o.Header.Id).DefaultIfEmpty(0).Max();
        var created = spawns.Select(c => SpawnedObject(c, all.First(p => p.Pid == c.Pid), ++id)).ToArray();
        var layers = original.ObjectLayers.Select(l => l.Elevation != 0 ? l : l with { Objects = l.Objects.Concat(created).ToArray() }).ToArray();
        _areas[map] = area with { Map = original with { ObjectLayers = layers, Prototypes = all } };
        TempleRevision++;
    }
    private void ResetSpawnedCritters()
    {
        _spawnedCritters.Clear();
        foreach (var (map, original) in _unspawnedMaps) if (_areas.TryGetValue(map, out var area)) _areas[map] = area with { Map = original };
        _unspawnedMaps.Clear();
    }

    /// <summary>
    /// critter_attempt_placement(obj, tile, 0) as CE's _obj_attempt_placement(radius 1): a free hex is kept; for a blocked
    /// one its search loop runs to distance 6 each time (it never stops early), so the result is the first direction whose
    /// hex 6 away is free and reachable for the dude, else direction 5's.
    /// </summary>
    private void PlaceSpawnedCritter(int map, int pid, int tile)
    {
        if (CritterPrototype(map, pid) == null || !HexNavigation.Valid(tile)) return;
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
        _spawnedCritters.Add(new SavedSpawnedCritter(map, $"spawn:{map}:critter:{next}", pid, tile));
        InstallSpawnedCritters(map);
    }

    /// <summary>acgecko destroy_p_proc: the dead gecko leaves its Make_Geckos count (MVAR 1 or 2).</summary>
    private void RunGeckoDeath(int map, string key)
    {
        if (SpawnedCritter(map, key) is not { } gecko) return;
        int counter = gecko.Pid == ArroyoGeckoProfile.LittlePid ? ArroyoGeckoProfile.LittleCounter : ArroyoGeckoProfile.ToughCounter;
        _scriptMapVars[(map, counter)] = ScriptVariable(IntVariableScope.Map, counter, map) - 1;
        TempleRevision++;
    }

    private SavedSpawnedCritter[]? CaptureSpawnedCritters() => _spawnedCritters.Count == 0 ? null : _spawnedCritters.ToArray();
    /// <summary>On load (before the corpses): every spawned critter is a known gecko on a valid hex of a restored area, keys in order.</summary>
    private void RestoreSpawnedCritters(SavedSpawnedCritter[]? saved)
    {
        if (saved == null) return;
        if (saved.Length > 64 || ScriptProfile() is not { GeckosVerified: true } || saved.Any(c => c?.Key == null))
            throw new InvalidDataException("Checkpoint spawned critters need the verified gecko profile.");
        foreach (int map in saved.Select(c => c.Map).Distinct())
        {
            var rows = saved.Where(c => c.Map == map).ToArray();
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].Key != $"spawn:{map}:critter:{i + 1}" || rows[i].Pid is not (ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid)
                    || map != ArgardenHerbProfile.Map || !_areas.ContainsKey(map) || !HexNavigation.Valid(rows[i].Tile) || CritterPrototype(map, rows[i].Pid) == null)
                    throw new InvalidDataException("Checkpoint spawned critter is invalid.");
        }
        _spawnedCritters.AddRange(saved);
        foreach (int map in saved.Select(c => c.Map).Distinct()) InstallSpawnedCritters(map);
    }
    /// <summary>On load (after the corpses): Make_Geckos's MVAR 1 / MVAR 2 count the geckos still alive.</summary>
    private void ValidateGeckoCounts()
    {
        foreach (int map in _spawnedCritters.Select(c => c.Map).Distinct())
            foreach (var (pid, counter) in new[] { (ArroyoGeckoProfile.LittlePid, ArroyoGeckoProfile.LittleCounter), (ArroyoGeckoProfile.ToughPid, ArroyoGeckoProfile.ToughCounter) })
                if (ScriptVariable(IntVariableScope.Map, counter, map) != _spawnedCritters.Count(c => c.Map == map && c.Pid == pid && !IsDefeated(map, c.Key)))
                    throw new InvalidDataException("Checkpoint gecko counters differ from the geckos alive.");
    }
}
