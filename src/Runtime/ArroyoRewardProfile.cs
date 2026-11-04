using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// Audited first-entry XP and karma/reputation subset, at any level (CharacterProgression). map_enter gives 600 XP when G10=2
/// (the Speech result) and 300 XP for any other passed trial (G10=1: Cameron yielded or was killed). Karma and Arroyo
/// reputation each rise by 15; Cameron's death (actemvil destroy_p_proc) had lowered them by 10 and 5 beforehand.
/// </summary>
public sealed class ArroyoRewardProfile
{
    public const int BaseExperience = 600, OtherTrialExperience = 300;
    public const string MapHash = "0EDCDFF2AFB6FAC7E8203CE9EAE8BA4663D37F3BE112D3EF4713AF3093D8D52A";
    public const string RpuMapHash = "DD8C7B1BAC13FB0A661C169DF6BD2D5212DC16A825DFAF3BCDEA936C3695BEA5";
    public const string ProgramHash = "DB21D0CEA597C67D8597D7B98FEB252823DDF27D747FE9C710DB17720E319D48";
    public const string RpuProgramHash = "A3997B67B564CDB2D9DB11DAA49DC81087FD1AA925340855966F9A725C21936F";
    public string Fingerprint { get; }
    public string EntryGlobalsFingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Fingerprint + "|entry-globals-neutral-v1")));
    public SavedArroyoGlobals EntryGlobals() => new(EntryGlobalsFingerprint,15,65,41);
    /// <summary>After killing Cameron: karma 0 - 10 + 15 = 5 (still the Wanderer tier, G41) and reputation 50 - 5 + 15 = 60.</summary>
    public SavedArroyoGlobals EntryGlobalsAfterCameronKilled() => new(EntryGlobalsFingerprint,5,60,41);
    public static int Experience(bool speech) => speech ? BaseExperience : OtherTrialExperience;
    internal ArroyoRewardProfile(bool isRpu = false)
    {
        string mapHash = isRpu ? RpuMapHash : MapHash;
        string programHash = isRpu ? RpuProgramHash : ProgramHash;
        string globalHash = isRpu ? TempleSpeechProfile.RpuGlobalHash : TempleSpeechProfile.GlobalHash;
        Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            mapHash + "|" + programHash + "|" + globalHash + "|arroyo-first-entry-speech-neutral-v1")));
    }
    internal bool Matches(MapDocument map)
    {
        bool isVanilla = map.Source is { Path: "maps/arvillag.map", Size: 216200, Sha256: MapHash } && map.MapProgram?.Sha256 == ProgramHash;
        bool isRpu = map.Source is { Path: "maps/arvillag.map", Size: 410628, Sha256: RpuMapHash } && map.MapProgram?.Sha256 == RpuProgramHash;
        return (isVanilla || isRpu) && map.Prefix.Header.MapIndex == 4 && map.Prefix.Header.ScriptIndex == 27;
    }
    public static ArroyoRewardProfile Create(MapDocument map,Func<string,GameResource> read)
    {
        bool isRpu = map.Source.Sha256 == RpuMapHash;
        var profile = new ArroyoRewardProfile(isRpu);
        var program = IntProgram.Read(read("scripts/arvillag.int"));
        var globals = GameGlobalFile.Read(read("data/vault13.gam"));
        var metadata = ScriptListMetadata.Read(read("scripts/scripts.lst"),26);
        string expectedProgHash = isRpu ? RpuProgramHash : ProgramHash;
        int expectedProgSize = isRpu ? 3320 : 5188;
        string expectedGlobalHash = isRpu ? TempleSpeechProfile.RpuGlobalHash : TempleSpeechProfile.GlobalHash;
        string expectedListHash = isRpu ? TempleInitialGateProfile.RpuListHash : TempleInitialGateProfile.ListHash;
        if (!profile.Matches(map) || program.Source is not { Path: "scripts/arvillag.int" } prog || prog.Size != expectedProgSize || prog.Sha256 != expectedProgHash
            || globals.Source.Sha256 != expectedGlobalHash || globals.Entries[10].Value != 0
            || globals.Entries[0].Value != 0 || globals.Entries[47].Value != 50 || Enumerable.Range(37,9).Any(i => globals.Entries[i].Value != 0)
            || metadata.Source.Sha256 != expectedListHash || metadata.ProgramPath != "scripts/arvillag.int")
            throw new InvalidDataException("Unknown Arroyo first-entry reward sources.");
        void Span(int start,params (ushort,int?)[] expected)
        {
            if (!program.Instructions.Where(i => i.Offset >= start).Take(expected.Length).Select(i => (i.Opcode,i.OperandBits)).SequenceEqual(expected))
                throw new InvalidDataException($"Arroyo first-entry reward instructions changed at {start}.");
        }
        if (isRpu)
        {
            Span(464, (0xC001, 1624), (0xC001, 14), (0xC001, 0), (0x810B, null), (0x802F, null));
            Span(534, (0xC001, 0), (0xC001, 0), (0x80C5, null), (0xC001, 15), (0x8039, null), (0x80C6, null));
            for (int i = 0; i < 9; i++) Span(606 + 14 * i, (0xC001, 37 + i), (0xC001, 0), (0x80C6, null));
            for (int i = 0; i < 4; i++) Span(796 + 46 * i, (0xC001, 842 + 46 * i), (0xC001, 0), (0x8012, null),
                (0xC001, 1000 - 250 * i), (0x8036, null), (0x802F, null), (0xC001, 37 + i), (0xC001, 1), (0x80C6, null), (0xC001, 1178), (0x8004, null));
            Span(980, (0xC001, 1026), (0xC001, 0), (0x8012, null), (0xC001, -250), (0x8038, null), (0x802F, null),
                (0xC001, 41), (0xC001, 1), (0x80C6, null), (0xC001, 1178), (0x8004, null));
            Span(1178, (0xC001, 47), (0xC001, 47), (0x80C5, null), (0xC001, 15), (0x8039, null), (0x80C6, null));
            Span(1374, (0xC001, 1516), (0xC001, 10), (0x80C5, null), (0xC001, 2), (0x8033, null), (0x802F, null),
                (0xC001, 600), (0xC001, 0), (0x8031, null), (0xC001, 0), (0x8032, null), (0x80A1, null));
            Span(1516, (0xC001, 300), (0x80A1, null));
        }
        else
        {
            Span(2370,(0xC001,3318),(0xC001,14),(0xC001,0),(0x810B,null),(0x802F,null));
            Span(2440,(0xC001,0),(0xC001,0),(0x80C5,null),(0xC001,15),(0x8039,null),(0x80C6,null));
            for (int i=0;i<9;i++) Span(2488+14*i,(0xC001,37+i),(0xC001,0),(0x80C6,null));
            // The neutral profile yields karma 15: all four positive tiers fail, then Wanderer succeeds.
            for (int i=0;i<4;i++) Span(2614+46*i,(0xC001,2660+46*i),(0xC001,0),(0x80C5,null),
                (0xC001,1000-250*i),(0x8036,null),(0x802F,null),(0xC001,37+i),(0xC001,1),(0x80C6,null),(0xC001,3004),(0x8004,null));
            Span(2798,(0xC001,2846),(0xC001,0),(0x80C5,null),(0xC001,250),(0x8046,null),(0x8038,null),(0x802F,null),
                (0xC001,41),(0xC001,1),(0x80C6,null),(0xC001,3004),(0x8004,null));
            Span(3004,(0xC001,47),(0xC001,47),(0x80C5,null),(0xC001,15),(0x8039,null),(0x80C6,null));
            Span(3164,(0xC001,3270),(0xC001,10),(0x80C5,null),(0xC001,2),(0x8033,null),(0x802F,null),
                (0xC001,300),(0xC001,300),(0x8039,null),(0xC001,0),(0x8031,null),(0xC001,0),(0x8032,null),(0x80A1,null));
            Span(3270,(0xC001,300),(0x80A1,null));
        }
        return profile;
    }
}
