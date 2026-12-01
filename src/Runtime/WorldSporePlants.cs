using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// PRL-02 Spore Plants (acsporpl.int, vanilla hash). destroy_p_proc @2700: MVAR 1 += 1; when MVAR 1 == 2 (the two plants of
/// arvillag) → display 18:150, GVAR_KILL_EVIL_PLANTS (9) = 7, karma + 0 and 100 XP. Hakunin pays for GVAR 9 == 7 through
/// the dialogue interpreter. The counters live in the script world (SavedScriptWorld); the deaths in the combat block.
/// </summary>
public static class ArroyoSporePlantProfile
{
    public const string Program = "scripts/acsporpl.int";
    public const string Hash = "4771F60791A0F246BCAEDBBEB5B63EC3135EDF00776456D0A476C0F16F211D76";
    public const int Size = 3850, VillageMap = 4, CounterVariable = 1, Plants = 2, PlantGlobal = 9, PlantGlobalDone = 7, Experience = 100;
    static readonly (ushort, int?)[] Destroy =
    {
        (0xC001,1),(0xC001,1),(0x80C3,null),(0xC001,1),(0x8039,null),(0x80C4,null),(0xC001,3392),(0xC001,1),(0x80C3,null),(0xC001,2),
        (0x8033,null),(0x802F,null),(0xC001,18),(0xC001,150),(0x8105,null),(0x80B8,null),(0xC001,9),(0xC001,7),(0x80C6,null),
        (0xC001,0),(0xC001,0),(0x80C5,null),(0xC001,0),(0x8039,null),(0x80C6,null),
    };
    static readonly (ushort, int?)[] Reward =
    {
        (0xC001,100),(0x80A1,null),(0xC001,14),(0xC001,100),(0x8105,null),(0xC001,100),(0x8039,null),(0xC001,14),(0xC001,101),(0x8105,null),
        (0x8039,null),(0x80B8,null),
    };
    /// <summary>RPU's acsporpl.int (rpu.dat): the same destroy_p_proc (MVAR 1 + 1; at 2 the 18:150 line, GVAR 9 = 7, karma, 100 XP).</summary>
    public const string RpuHash = "99B5AB75AD8DC8FBB3C535EF0330EF0D11875EB4A2473362EC7FE3BA64684333";
    public const int RpuSize = 2872;
    static readonly (ushort, int?)[] RpuDestroy =
    {
        (0xC001,1),(0xC001,1),(0x80C3,null),(0xC001,1),(0x8039,null),(0x80C4,null),(0xC001,1572),(0xC001,1),(0x80C3,null),(0xC001,2),
        (0x8033,null),(0x802F,null),(0xC001,18),(0xC001,150),(0x8105,null),(0x80B8,null),(0xC001,9),(0xC001,7),(0x80C6,null),
        (0xC001,0),(0xC001,0),(0x80C5,null),(0xC001,0),(0x8039,null),(0x80C6,null),
    };
    public static void Verify(IntProgram program)
    {
        if (program.Source is { Path: Program, Size: RpuSize, Sha256: RpuHash })
        {
            if (program.Procedures[3] is { Name: "destroy_p_proc", BodyOffset: 758 } && ArroyoHostilityProfile.Match(program, 760, RpuDestroy) != null
                && ArroyoHostilityProfile.Match(program, 1482, new (ushort, int?)[] { (0xC001,100),(0x80A1,null),(0xC001,14),(0xC001,100),(0x8105,null) }) != null) return;
            throw new InvalidDataException("RPU acsporpl.int evidence changed.");
        }
        if (program.Source is not { Path: Program, Size: Size, Sha256: Hash }) throw new InvalidDataException("Unknown acsporpl.int profile.");
        static void Span(IntProgram p, int start, (ushort, int?)[] expected)
        {
            var found = p.Instructions.Where(i => i.Offset >= start).Take(expected.Length).ToArray();
            if (found.FirstOrDefault()?.Offset != start || !found.Select(i => (i.Opcode, i.OperandBits)).SequenceEqual(expected))
                throw new InvalidDataException($"acsporpl.int evidence changed at {start}.");
        }
        if (program.Procedures[4] is not { Name: "destroy_p_proc", BodyOffset: 2700 }) throw new InvalidDataException("acsporpl.int destroy_p_proc moved.");
        Span(program, 2702, Destroy); Span(program, 3344, Reward);
    }
}

public sealed partial class WorldSession
{
    private readonly List<string> _deathLines = new();
    /// <summary>Lines the death scripts displayed since the last read (display_msg), for the message log.</summary>
    public string[] TakeDeathLines() { var lines = _deathLines.ToArray(); _deathLines.Clear(); return lines; }

    private bool IsVerifiedPlant(int map, string key, out MapObject? plant)
    {
        plant = null;
        if (map != ArroyoSporePlantProfile.VillageMap || ScriptProfile() is not { SporePlantsVerified: true } || !_areas.TryGetValue(map, out var area)
            || area.Map.Prefix.GlobalVariables.Length <= ArroyoSporePlantProfile.CounterVariable) return false;
        plant = area.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Pid == SporePlantPid);
        var sid = plant?.Header.Sid;
        return plant != null && area.Map.ScriptBindings.Any(b => b.Sid == sid && b.Program.Path == ArroyoSporePlantProfile.Program
            && b.Program.Sha256 is ArroyoSporePlantProfile.Hash or ArroyoSporePlantProfile.RpuHash);
    }

    /// <summary>Runs the destroy_p_proc of each critter that just died (combat, explosion or the debug kill): plants, geckos, villagers.</summary>
    private void RunDeathScripts(IEnumerable<(int Map, string Key)> deaths, Func<string, bool>? sourceIsDude = null)
    {
        foreach (var (map, key) in deaths)
        {
            bool playerCaused = sourceIsDude?.Invoke(key) ?? true;
            // acgecko and the Arroyo NPC scripts (WorldArgardenGeckos / WorldArroyoHostility) have their own destroy_p_proc.
            RunGeckoDeath(map, key); RunScriptDeath(map, key, playerCaused); RunPartyDeath(map, key);
            RunGrazingDeath(map, key, playerCaused);
            RunKeengDeath(map, key);
            RunKlamathGeckoDeath(map, key);
            RunScorpionTailDeath(map, key);
            if (!IsVerifiedPlant(map, key, out _)) continue;
            int count = ScriptVariable(IntVariableScope.Map, ArroyoSporePlantProfile.CounterVariable, map) + 1;
            _scriptMapVars[(map, ArroyoSporePlantProfile.CounterVariable)] = count;
            if (count != ArroyoSporePlantProfile.Plants) continue;
            var profile = ScriptProfile()!;
            _deathLines.Add(profile.Message(18, 150));
            _scriptGlobals[ArroyoSporePlantProfile.PlantGlobal] = ArroyoSporePlantProfile.PlantGlobalDone;
            _scriptGlobals[0] = GlobalValue(0); // karma + 0, as the script writes it
            _scriptExperience += ArroyoSporePlantProfile.Experience; GainExperience(ArroyoSporePlantProfile.Experience);
            _deathLines.Add($"{profile.Message(14, 100)}{ArroyoSporePlantProfile.Experience}{profile.Message(14, 101)}");
            TempleRevision++;
        }
    }

    /// <summary>On load: the plant counter equals the verified plants lying dead (the deaths and the counter are saved apart).</summary>
    private void ValidatePlantDeaths()
    {
        if (ScriptProfile() is not { SporePlantsVerified: true } || !_areas.ContainsKey(ArroyoSporePlantProfile.VillageMap)) return;
        int dead = _defeated.Keys.Count(k => IsVerifiedPlant(k.Map, k.Key, out _));
        int counter = ScriptVariable(IntVariableScope.Map, ArroyoSporePlantProfile.CounterVariable, ArroyoSporePlantProfile.VillageMap);
        if (counter != dead) throw new InvalidDataException("Checkpoint Spore Plant counter differs from the plants lying dead.");
    }
}
