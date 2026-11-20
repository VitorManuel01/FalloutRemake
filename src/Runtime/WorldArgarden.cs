using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// PRL-02 argarden.int (vanilla hash), the herb part of map_enter_p_proc: on the first entry (MVAR 0 == 0) and again once
/// 24 game hours passed (MVAR 0 = game_time each time; not on a load), Make_Plants creates 2–4 Broc Flowers (PID 272)
/// then 2–4 Xander Roots (271), each moved to tile_num_in_dir(MVAR 5, random(0,5), random(0,10)) where MVAR 5 cycles
/// 18682 → 23323 → 28695; and a Broc Flower is kept at hex 24298. Make_Geckos runs first (<see cref="ArroyoGeckoProfile"/>);
/// the light level is outside this subset. The herbs lie on the floor as script floor items (SavedScriptWorld).
/// </summary>
public static class ArgardenHerbProfile
{
    public const string Program = "scripts/argarden.int";
    public const string Hash = "078C6840651742B9D92C7AE688507306E4ACFDD68E9C196EAC43353A81FA05AF";
    public const int Size = 8154, Map = 35, StampVariable = 0, CycleVariable = 5, BrocPid = 272, XanderPid = 271, GuardHex = 24298;
    public const int RespawnTicks = 24 * 60 * 60 * 10;
    public static readonly int[] Bases = { 18682, 23323, 28695 };
    static readonly (ushort, int?)[] FirstEntry =
    {
        (0xC001,3574),(0xC001,0),(0x80C3,null),(0xC001,0),(0x8033,null),(0x802F,null),(0xC001,0),(0x80EA,null),(0x80C4,null),(0xC001,3458),
        (0x800D,null),(0xC001,0),(0xC001,5),(0x8005,null),(0x801A,null),(0xC001,3482),(0x800D,null),(0xC001,0),(0xC001,6),(0x8005,null),
        (0x801A,null),(0xC001,3574),(0xC001,24298),(0xC001,0),(0xC001,272),(0x80BB,null),(0x8045,null),(0x802F,null),(0xC001,272),(0xC001,0),
        (0xC001,0),(0xC001,1),(0x8046,null),(0x80B7,null),(0xC001,0),(0x8031,null),(0xC001,0),(0x8032,null),(0xC001,24298),(0xC001,0),
        (0x80B6,null),(0x801A,null),
    };
    static readonly (ushort, int?)[] Respawn =
    {
        (0xC001,3792),(0x80EA,null),(0xC001,0),(0x80C3,null),(0x803A,null),(0xC001,24),(0xC001,60),(0xC001,60),(0xC001,10),(0x803B,null),
        (0x803B,null),(0x803B,null),(0x8036,null),(0xC001,22),(0xC001,0),(0x810B,null),(0x8045,null),(0x803E,null),(0x802F,null),(0xC001,0),
        (0x80EA,null),(0x80C4,null),
    };
    static readonly (ushort, int?)[] PlantLoop =
    {
        (0xC001,5),(0xC001,28695),(0x80C4,null),(0xC001,7186),(0x8004,null),(0xC001,7186),(0xC001,5),(0x80C3,null),(0xC001,28695),(0x8033,null),
        (0x802F,null),(0xC001,5),(0xC001,18682),(0x80C4,null),(0xC001,272),(0xC001,0),(0xC001,0),(0xC001,1),(0x8046,null),(0x80B7,null),
        (0xC001,4),(0x8031,null),(0xC001,5),(0x80C3,null),(0xC001,0),(0xC001,5),(0x80B4,null),(0xC001,0),(0xC001,10),(0x80B4,null),
        (0x80D5,null),
    };
    public static void Verify(IntProgram program)
    {
        if (program.Source is not { Path: Program, Size: Size, Sha256: Hash }) throw new InvalidDataException("Unknown argarden.int profile.");
        static void Span(IntProgram p, int start, (ushort, int?)[] expected)
        {
            var found = p.Instructions.Where(i => i.Offset >= start).Take(expected.Length).ToArray();
            if (found.FirstOrDefault()?.Offset != start || !found.Select(i => (i.Opcode, i.OperandBits)).SequenceEqual(expected))
                throw new InvalidDataException($"argarden.int evidence changed at {start}.");
        }
        if (program.Procedures[3].Name != "map_enter_p_proc" || program.Procedures[6] is not { Name: "Make_Plants", BodyOffset: 6898 })
            throw new InvalidDataException("argarden.int procedures moved.");
        Span(program, 3402, FirstEntry); Span(program, 3574, Respawn);
        // The Broc (@7126) and Xander (@7516) loops: same cycle and placement; they differ only by the created PID.
        Span(program, 7126, PlantLoop);
        Span(program, 7516, PlantLoop.Select(i => i == ((ushort)0xC001, (int?)BrocPid) ? ((ushort)0xC001, (int?)XanderPid)
            : i == ((ushort)0xC001, (int?)7186) ? ((ushort)0xC001, (int?)7576) : i).ToArray());
    }
    /// <summary>The MVAR 5 cycle of Make_Plants (an unexpected value is kept, as the script's if-chain does).</summary>
    public static int Next(int tile) => tile switch { 0 => 18682, 18682 => 23323, 23323 => 28695, 28695 => 18682, _ => tile };
    /// <summary>CE tileGetTileInDirection: one step at a time; a step off the grid keeps the last valid hex.</summary>
    public static int TileInDirection(int tile, int rotation, int distance)
    {
        for (int i = 0; i < distance; i++) { if (FalloutGrid.Neighbor(tile, rotation) is not int next) break; tile = next; }
        return tile;
    }
}

public sealed partial class WorldSession
{
    /// <summary>argarden map_enter_p_proc's herb part for an actual entry (never on a load: metarule 22 is false only then).</summary>
    private void RunArgardenEnter()
    {
        if (CurrentMap != ArgardenHerbProfile.Map || ScriptProfile() is not { ArgardenVerified: true } profile || !_areas.TryGetValue(ArgardenHerbProfile.Map, out var garden)
            || garden.Map.Prefix.GlobalVariables.Length <= ArgardenHerbProfile.CycleVariable || garden.Map.MapProgram?.Sha256 != ArgardenHerbProfile.Hash) return;
        int map = ArgardenHerbProfile.Map, now = (int)Math.Min(int.MaxValue, GameTime);
        int stamp = ScriptVariable(IntVariableScope.Map, ArgardenHerbProfile.StampVariable, map);
        if (stamp == 0 || now - stamp >= ArgardenHerbProfile.RespawnTicks)
        {
            _scriptMapVars[(map, ArgardenHerbProfile.StampVariable)] = now;
            // call Make_Geckos; call Make_Plants (both draw from the same random source, in that order).
            if (profile.GeckosVerified) MakeGeckos(garden);
            MakePlants(garden);
        }
        if (_areas[map].Items.GroundUnitsAt(ArgardenHerbProfile.BrocPid, 0, ArgardenHerbProfile.GuardHex) == 0)
            Spawn(_areas[map], ArgardenHerbProfile.BrocPid, ArgardenHerbProfile.GuardHex);
        RunKillBratEnter();
    }
    private int NextCycleTile()
    {
        int cycle = ArgardenHerbProfile.Next(ScriptVariable(IntVariableScope.Map, ArgardenHerbProfile.CycleVariable, ArgardenHerbProfile.Map));
        _scriptMapVars[(ArgardenHerbProfile.Map, ArgardenHerbProfile.CycleVariable)] = cycle;
        return cycle;
    }
    /// <summary>
    /// Make_Geckos: below 4 Little Geckos (MVAR 1) random(4,7) more, below 7 random(0,3); below 1 Tough Lil Gecko (MVAR 2)
    /// random(1,1), below 3 random(0,2). Each is created with SID 200 (ACGecko), counted, and placed by
    /// critter_attempt_placement at tile_num_in_dir(the MVAR 5 cycle, random(0,5), random(0,10)).
    /// </summary>
    private void MakeGeckos(WorldArea garden)
    {
        int map = ArgardenHerbProfile.Map;
        foreach (var (pid, counter, low, high) in new[] { (ArroyoGeckoProfile.LittlePid, ArroyoGeckoProfile.LittleCounter, 4, 7), (ArroyoGeckoProfile.ToughPid, ArroyoGeckoProfile.ToughCounter, 1, 3) })
        {
            int have = ScriptVariable(IntVariableScope.Map, counter, map);
            int count = have < low ? (pid == ArroyoGeckoProfile.LittlePid ? ScriptRandom(4, 7) : ScriptRandom(1, 1))
                : have < high ? ScriptRandom(0, high - low) : 0;
            for (int i = 0; i < count; i++)
            {
                int cycle = NextCycleTile(), tile = 0;
                while (tile <= 0) { int rotation = ScriptRandom(0, 5), distance = ScriptRandom(0, 10); tile = ArgardenHerbProfile.TileInDirection(cycle, rotation, distance); }
                _scriptMapVars[(map, counter)] = ScriptVariable(IntVariableScope.Map, counter, map) + 1;
                PlaceSpawnedCritter(map, pid, tile);
            }
        }
    }
    private void MakePlants(WorldArea garden)
    {
        foreach (int pid in new[] { ArgardenHerbProfile.BrocPid, ArgardenHerbProfile.XanderPid })
        {
            int count = ScriptRandom(2, 4);
            for (int i = 0; i < count; i++)
            {
                int cycle = NextCycleTile();
                int rotation = ScriptRandom(0, 5), distance = ScriptRandom(0, 10);
                Spawn(garden, pid, ArgardenHerbProfile.TileInDirection(cycle, rotation, distance));
            }
        }
    }
    private void Spawn(WorldArea garden, int pid, int hex)
    {
        if (ItemPrototype(ArgardenHerbProfile.Map, pid) is not { Type: 0 } proto || !HexNavigation.Valid(hex)) return;
        string key = $"grant:script:{ArgardenHerbProfile.Map}:spawn:{pid}";
        garden.Items.SpawnScriptItem(SpawnedItem(key, ArgardenHerbProfile.Map, proto), proto, 1, new ActorLocation(ArgardenHerbProfile.Map, 0, hex, 0));
        TempleRevision++;
    }
}
