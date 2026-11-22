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
    /// <summary>
    /// RPU's acdog.int (rpu.dat): the same join (map 35, within 6 hexes, LVAR 0 == 0 → party, float 14:905, team 0,
    /// GVAR 191 = 2), leave (another map: party_remove, team 1, LVAR 0 = 2) and destroy_p_proc (GVAR 191 = 4, MVAR 7 = 1 on
    /// map 35); its map_enter_p_proc hides the dog while GVAR 191 is 0 or 3 and, from day 360, sets GVAR 191 = 6 unless
    /// he was rescued (5) and destroys him (which runs destroy_p_proc). Following and wandering are presentation.
    /// </summary>
    public const string RpuHash = "62135C38811D1C35144F6DAA92F5A02B94C160A1E143C0CC38C40047277CAC62";
    public const int RpuSize = 1248, RpuLastDay = 360;
    static readonly (ushort, int?)[] RpuEnter =
    {
        (0xC001,1154),(0x80EA,null),(0xC001,864000),(0x803C,null),(0xC001,360),(0x8036,null),(0x802F,null),(0xC001,1132),(0xC001,191),(0x80C5,null),
        (0xC001,5),(0x8034,null),(0x802F,null),(0xC001,191),(0xC001,6),(0x80C6,null),(0x80BC,null),(0x80F4,null),
    };
    static readonly (ushort, int?)[] RpuVisibility =
    {
        (0xC001,1214),(0xC001,191),(0x80C5,null),(0xC001,0),(0x8033,null),(0xC001,191),(0x80C5,null),(0xC001,3),(0x8033,null),(0x803F,null),
        (0x802F,null),(0x80BC,null),(0xC001,1),(0x80E3,null),
    };
    static readonly (ushort, int?)[] RpuJoin =
    {
        (0xC001,730),(0x8101,null),(0xC001,35),(0x8033,null),(0xC001,1),(0x80BC,null),(0xC001,666),(0x80F3,null),(0x803E,null),(0x802F,null),
        (0xC001,582),(0x80BC,null),(0x80BF,null),(0x80D3,null),(0xC001,6),(0x8037,null),(0xC001,0),(0x80C1,null),(0xC001,0),(0x8033,null),
        (0x803E,null),(0x802F,null),(0xC001,0),(0xC001,1),(0x80C2,null),(0x80BC,null),(0x8124,null),(0x80BC,null),(0xC001,14),(0xC001,905),
        (0x8105,null),(0xC001,8),(0x810A,null),(0x80BC,null),(0xC001,1),(0xC001,6),(0xC001,0),(0x8102,null),(0x801A,null),(0xC001,191),
        (0xC001,2),(0x80C6,null),
    };
    public static bool IsRpu(IntProgram program) => program.Source is { Path: Program, Size: RpuSize, Sha256: RpuHash };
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
        if (IsRpu(program))
        {
            if (program.Procedures.Select(p => (p.Name, p.BodyOffset)).Skip(2).SequenceEqual(new[] { ("critter_p_proc", 424), ("destroy_p_proc", 994), ("map_enter_p_proc", 1066) })
                && ArroyoHostilityProfile.Match(program, 426, RpuJoin) != null && ArroyoHostilityProfile.Match(program, 1068, RpuEnter) != null
                && ArroyoHostilityProfile.Match(program, 1154, RpuVisibility) != null && SmokeDeathProfile.Verify(program)) return;
            throw new InvalidDataException("RPU acdog.int evidence changed.");
        }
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
        // CMP-001: a Smoke who falls fighting beside the dude runs this destroy_p_proc.
        if (!SmokeDeathProfile.Verify(program)) throw new InvalidDataException("acdog.int destroy_p_proc evidence changed.");
    }
}

public sealed partial class WorldSession
{
    private (MapObject Dog, ScriptBinding Binding)? SmokeSource()
    {
        if (ScriptProfile() is not { SmokeVerified: true } || !_areas.TryGetValue(ArroyoSmokeProfile.GardenMap, out var garden)) return null;
        var binding = garden.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == ArroyoSmokeProfile.Program
            && b.Program.Sha256 is ArroyoSmokeProfile.Hash or ArroyoSmokeProfile.RpuHash);
        var dog = binding == null ? null : garden.Map.AllObjects.FirstOrDefault(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1);
        return dog == null ? null : (dog, binding!);
    }
    public string? SmokeKey => SmokeSource()?.Dog.Key;
    private bool SmokeRpu => SmokeSource()?.Binding.Program.Sha256 == ArroyoSmokeProfile.RpuHash;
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
    /// The garden dog is drawn only while it waits there (hidden before the quest, gone with the player after) or lies where
    /// he fell fighting beside the dude (CMP-001); an object a verified script hid or destroyed (Nagor gone, a dog Kill_Brat
    /// destroyed) is not drawn either.
    /// </summary>
    public bool HidesObject(int map, string key) => SulikAwayFromHome(map, key) || ScriptHidden(map, key)
        || map == ArroyoSmokeProfile.GardenMap && key == SmokeKey && Smoke != SmokeStatus.Waiting && !IsDefeated(map, key);

    /// <summary>
    /// Smoke at home in arvillag (LVAR 0 == 2): CE carried the party dog out of argarden, and acdog's other branch (Vanilla and
    /// RPU) has him roam while visible: random(0,49) == 1 → a hex random(1,3) from Nagor_Tile in direction random(0,5), run
    /// beyond 5 hexes, else walk. acnagor's critter_p_proc sets Nagor_Tile to Nagor's own hex on every call. The record (on
    /// argarden's elevation) is returned on the dude's elevation, for the presentation to draw. Null when he is not home,
    /// a script took him off (Kill_Brat, RPU's day 360) or Nagor is not standing in the village.
    /// </summary>
    public (MapObject Dog, int NagorTile)? SmokeAtHome()
    {
        if (CurrentMap != 4 || Smoke != SmokeStatus.Home || SmokeSource() is not { } source || ScriptHidden(ArroyoSmokeProfile.GardenMap, source.Dog.Key)
            || GlobalValue(ArroyoSmokeProfile.DogGlobal) == 6 || ScriptProfile() is not { } profile) return null;
        var sids = Current.Map.ScriptBindings.Where(b => b.Program.Path == ArroyoBratProfile.NagorProgram && profile.Program(b.Program.Path)?.Source.Sha256 == b.Program.Sha256)
            .Select(b => b.Sid).ToHashSet();
        MapObject? nagor = Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid)).Select(o => EffectiveObject(CurrentMap, o))
            .FirstOrDefault(o => (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, o.Key) && HexNavigation.Valid(o.Header.Tile));
        if (nagor == null || nagor.Header.Elevation != Location.Elevation) return null;
        return (source.Dog with { Header = source.Dog.Header with { Elevation = Location.Elevation } }, nagor.Header.Tile);
    }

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
