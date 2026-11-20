using System;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public enum SmokeStatus { Unavailable, Hidden, Waiting, Following, Home, Dead }
public sealed record SmokeEvent(SmokeStatus Status, string Text);

/// <summary>
/// PRL-02 Smoke (acdog.int, vanilla hash). critter_p_proc in argarden (MAP 35), once Nagor gave the quest (GVAR 191 != 0,
/// map_enter_p_proc shows the dog): within 6 hexes and LVAR 0 == 0 → LVAR 0 = 1, party_add, float 14:905, team 0, GVAR 191 = 2.
/// On any other map a following dog leaves the party (LVAR 0 = 2, team 1) and stays by Nagor_Tile. Nagor's Node009 then
/// pays 100 XP for GVAR 191 == 2 (run by the dialogue interpreter). The state lives in the script's own variables
/// (SavedScriptWorld), so nothing new is saved.
/// </summary>
public static class ArroyoSmokeProfile
{
    public const string Program = "scripts/acdog.int";
    public const string Hash = "E9837926CA0AE1BC24B1DA961DD461AA7679DA67552C89619274179ACB07F56D";
    public const int Size = 3124, DogGlobal = 191, JoinDistance = 6, FloatList = 14, FloatMessage = 905, GardenMap = 35;
    static readonly (ushort, int?)[] Join =
    {
        (0xC001,2710),(0x8101,null),(0xC001,35),(0x8033,null),(0xC001,1),(0x80BC,null),(0xC001,666),(0x80F3,null),(0x803E,null),(0x802F,null),
        (0xC001,2562),(0x80BC,null),(0x80BF,null),(0x80D3,null),(0xC001,6),(0x8037,null),(0xC001,0),(0x80C1,null),(0xC001,0),(0x8033,null),
        (0x803E,null),(0x802F,null),(0xC001,0),(0xC001,1),(0x80C2,null),(0x80BC,null),(0x8124,null),(0x80BC,null),(0xC001,14),(0xC001,905),
        (0x8105,null),(0xC001,8),(0x810A,null),(0x80BC,null),(0xC001,1),(0xC001,6),(0xC001,0),(0x8102,null),(0x801A,null),(0xC001,191),
        (0xC001,2),(0x80C6,null),
    };
    static readonly (ushort, int?)[] Leave =
    {
        (0xC001,2950),(0xC001,1),(0x80BC,null),(0xC001,666),(0x80F3,null),(0x802F,null),(0xC001,2800),(0xC001,0),(0x80C1,null),(0xC001,1),
        (0x8033,null),(0x802F,null),(0x80BC,null),(0x8125,null),(0x80BC,null),(0xC001,1),(0xC001,6),(0xC001,1),(0x8102,null),(0x801A,null),
        (0xC001,0),(0xC001,2),(0x80C2,null),
    };
    static readonly (ushort, int?)[] Visibility =
    {
        (0xC001,3090),(0xC001,191),(0x80C5,null),(0xC001,0),(0x8033,null),(0x802F,null),(0x80BC,null),(0xC001,1),(0x80E3,null),(0xC001,3100),
        (0x8004,null),(0x80BC,null),(0xC001,0),(0x80E3,null),
    };
    /// <summary>Throws unless acdog.int is the audited program (hash and the three spans the session reproduces).</summary>
    public static void Verify(IntProgram program)
    {
        if (program.Source is not { Path: Program, Size: Size, Sha256: Hash }) throw new InvalidDataException("Unknown acdog.int profile.");
        static void Span(IntProgram p, int start, (ushort, int?)[] expected)
        {
            var found = p.Instructions.Where(i => i.Offset >= start).Take(expected.Length).ToArray();
            if (found.FirstOrDefault()?.Offset != start || !found.Select(i => (i.Opcode, i.OperandBits)).SequenceEqual(expected))
                throw new InvalidDataException($"acdog.int evidence changed at {start}.");
        }
        if (program.Procedures[3].Name != "critter_p_proc" || program.Procedures[5].Name != "map_enter_p_proc")
            throw new InvalidDataException("acdog.int procedures moved.");
        Span(program, 2406, Join); Span(program, 2710, Leave); Span(program, 3048, Visibility);
    }
}

public sealed partial class WorldSession
{
    private (MapObject Dog, ScriptBinding Binding)? SmokeSource()
    {
        if (ScriptProfile() is not { SmokeVerified: true } || !_areas.TryGetValue(ArroyoSmokeProfile.GardenMap, out var garden)) return null;
        var binding = garden.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == ArroyoSmokeProfile.Program && b.Program.Sha256 == ArroyoSmokeProfile.Hash);
        var dog = binding == null ? null : garden.Map.AllObjects.FirstOrDefault(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1);
        return dog == null ? null : (dog, binding!);
    }
    public string? SmokeKey => SmokeSource()?.Dog.Key;
    public SmokeStatus Smoke
    {
        get
        {
            if (ScriptProfile() is not { SmokeVerified: true }) return SmokeStatus.Unavailable;
            int dog = GlobalValue(ArroyoSmokeProfile.DogGlobal);
            if (dog == 4) return SmokeStatus.Dead;
            if (dog == 0) return SmokeStatus.Hidden;
            if (SmokeSource() is not { } source)
                // The garden was never loaded: Nagor's quest is known, the dog was not met yet.
                return dog == 1 ? SmokeStatus.Waiting : SmokeStatus.Unavailable;
            return ScriptVariable(IntVariableScope.ScriptLocal, 0, ArroyoSmokeProfile.GardenMap, source.Dog.Header.Sid) switch
            {
                0 => SmokeStatus.Waiting, 1 => SmokeStatus.Following, 2 => SmokeStatus.Home, _ => SmokeStatus.Unavailable,
            };
        }
    }
    /// <summary>
    /// The garden dog is drawn only while it waits there (hidden before the quest, gone with the player after); an object a
    /// verified script hid or destroyed (Nagor gone, a dog Kill_Brat destroyed) is not drawn either.
    /// </summary>
    public bool HidesObject(int map, string key) => ScriptHidden(map, key)
        || map == ArroyoSmokeProfile.GardenMap && key == SmokeKey && Smoke != SmokeStatus.Waiting;

    /// <summary>acdog critter_p_proc for the current position (CE runs it every few ticks; the walker calls it per hex).</summary>
    public SmokeEvent? UpdateSmoke()
    {
        if (InCombat || _talk != null || SmokeSource() is not { } source) return null;
        SmokeStatus status = Smoke;
        int[] locals = (LocalBlock(ArroyoSmokeProfile.GardenMap, source.Dog.Header.Sid) ?? throw new InvalidDataException("acdog locals unavailable.")).ToArray();
        if (status == SmokeStatus.Waiting && CurrentMap == ArroyoSmokeProfile.GardenMap && Location.Elevation == source.Dog.Header.Elevation
            && FalloutGrid.Distance(Location.Hex, source.Dog.Header.Tile) < ArroyoSmokeProfile.JoinDistance)
        {
            locals[0] = 1; _scriptLocals[(ArroyoSmokeProfile.GardenMap, source.Dog.Header.Sid)] = locals;
            _scriptGlobals[ArroyoSmokeProfile.DogGlobal] = 2; TempleRevision++;
            return new(SmokeStatus.Following, ScriptProfile()!.Message(ArroyoSmokeProfile.FloatList, ArroyoSmokeProfile.FloatMessage));
        }
        if (status == SmokeStatus.Following && CurrentMap != ArroyoSmokeProfile.GardenMap)
        {
            locals[0] = 2; _scriptLocals[(ArroyoSmokeProfile.GardenMap, source.Dog.Header.Sid)] = locals; TempleRevision++;
            return new(SmokeStatus.Home, "Smoke corre de volta para Nagor.");
        }
        return null;
    }
}
