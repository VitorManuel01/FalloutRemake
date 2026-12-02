using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>PRL-01: the prologue maps a session may load (arcaves, artemple, arvillag, argarden, arbridge).</summary>
public static class ArroyoPrologue
{
    public static readonly int[] Maps = { 3, 126, 4, 35, 5 };
}

/// <summary>
/// PRL-02 Arroyo quest state (optional, inside v14). <see cref="WellRepaired"/>: aswell use_skill_on_p_proc ran once
/// (LVAR 0 = 1, arvillag MVAR 4 = 1, 100 XP). <see cref="JordanTrained"/>: acjordan Node003 ran (LVAR 7 = 1, +10 Melee
/// through critter_mod_skill, 8 game hours). Absent while nothing has happened.
/// </summary>
public sealed record SavedArroyoQuests([property: JsonRequired] string Profile, bool WellRepaired = false, bool JordanTrained = false);

public enum PrologueSkillUseStatus { Ready, NoTarget, NotSupported, TooFar, Busy, InCombat, AlreadyDone, UnverifiedSource }
public sealed record PrologueSkillUseResult(PrologueSkillUseStatus Status, int Experience = 0, int MessageId = 0, SkillCheckResult? Check = null);
public enum JordanTrainingStatus { Ready, NoJordan, Busy, InCombat, Refused, AlreadyTrained, UnverifiedSource }

/// <summary>
/// Hash- and bytecode-bound facts of the Arroyo village scripts PRL-02 runs (vanilla arvillag only; no RPU profile was
/// audited). Every number used by the session comes from a verified span, never from a guess.
/// </summary>
public sealed class ArroyoQuestProfile
{
    public const string WellProgram = "scripts/aswell.int", JordanProgram = "scripts/acjordan.int";
    public const string WellHash = "86F1BFCB26082A5B8B4BAEBDE2451C86529730DA2043B46CFF3AD9A194FDBDA2";
    public const string JordanHash = "DDAAB445E2CC45217661108F61DA311342A5E34D452941E4AEA6B5BB40B5B209";
    /// <summary>aswell use_skill_on_p_proc: action_being_used == SKILL_REPAIR and LVAR 0 == 0, no roll.</summary>
    public const int WellSkill = CharacterSkill.Repair, WellExperience = 100, WellMapVariable = 4;
    /// <summary>acjordan talk_p_proc: Node001 (refusal) when IN &lt; 4, LVAR 7 == 1 or Melee &lt; 36; Node003: +10 Melee, 8 hours.</summary>
    public const int JordanMinimumIntelligence = 4, JordanMinimumMelee = 36, JordanSkill = CharacterSkill.MeleeWeapons, JordanPoints = 10;
    public const int JordanTicks = 8 * 60 * 60 * 10;
    /// <summary>acjordan LVAR 7: Node003 ran (the training is given once).</summary>
    public const int JordanTrainedLocal = 7;
    /// <summary>arvillag, where the well and Jordan stand.</summary>
    public const int VillageMap = 4;
    /// <summary>aswell look_at/description: 100 while MVAR 4 == 0, 101 once repaired; acjordan Node003 reply 107.</summary>
    public const int WellBrokenMessage = 100, WellRepairedMessage = 101;
    public string Fingerprint { get; }
    internal ArroyoQuestProfile(bool rpu = false)
    {
        Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rpu
            ? ArroyoRewardProfile.RpuMapHash + "|" + RpuWellHash + "|" + RpuJordanHash + "|arroyo-quests-neutral-v1"
            : ArroyoRewardProfile.MapHash + "|" + WellHash + "|" + JordanHash + "|arroyo-quests-neutral-v1")));
    }
    /// <summary>
    /// RPU's aswell.int and acjordan.int (rpu.dat), audited from the bytecode: the same well (Repair with LVAR 0 == 0:
    /// 14:1005, 100 XP, MVAR 4 = 1, LVAR 0 = 1) and Jordan (Node001 for IN &lt; 4, LVAR 7 == 1 or Melee &lt; 36; Node002 offer;
    /// Node003 106, fades, 8 hours, +10 Melee, LVAR 7 = 1).
    /// </summary>
    public const string RpuWellHash = "4FCB4F900D1FCFE4D7B53EEDA197784EFA0B7D671CF8C9677CD0EAE92134DAA6";
    public const string RpuJordanHash = "0328AD0B730A523B7C0377B2D11CDF91F720E06AE4BEB8F603089E4F8EEF88A3";
    static readonly (ushort, int?)[] RpuWellSpan =
    {
        (0xC001,536),(0x80FA,null),(0xC001,13),(0x8033,null),(0xC001,0),(0x80C1,null),(0xC001,0),(0x8033,null),(0x803E,null),(0x802F,null),
        (0x80B9,null),(0xC001,14),(0xC001,1005),(0x8105,null),(0x80B8,null),(0xC001,100),(0x80A1,null),
    };
    static readonly (ushort, int?)[] RpuJordanGuard =
    {
        (0xC001,5866),(0x80BF,null),(0xC001,4),(0x80CA,null),(0xC001,4),(0x8037,null),(0xC001,7),(0x80C1,null),(0xC001,1),(0x8033,null),
        (0x803F,null),(0x80BF,null),(0xC001,4),(0x80AA,null),(0xC001,36),(0x8037,null),(0x803F,null),(0x802F,null),(0xC001,5856),(0x800D,null),
        (0xC001,0),(0xC001,12),(0x8005,null),
    };
    static readonly (ushort, int?)[] RpuJordanTraining =
    {
        (0x802B,null),(0xC001,213),(0xC001,106),(0xC001,50),(0x8120,null),(0xC001,600),(0x8136,null),(0xC001,600),(0x8137,null),(0xC001,288000),
        (0x80FC,null),(0x80BF,null),(0xC001,4),(0xC001,10),(0x813C,null),(0xC001,7),(0xC001,1),(0x80C2,null),
    };
    static readonly (ushort, int?)[] RpuJordanOffer =
    {
        (0x802B,null),(0xC001,213),(0xC001,103),(0x811E,null),(0xC001,4),(0xC001,213),(0xC001,104),(0xC001,14),(0xC001,50),(0x8121,null),
    };

    static readonly (ushort, int?)[] WellSpan =
    {
        (0xC001,2458),(0x80FA,null),(0xC001,13),(0x8033,null),(0xC001,0),(0x80C1,null),(0xC001,0),(0x8033,null),(0x803E,null),(0x802F,null),
        (0x80B9,null),(0xC001,14),(0xC001,1005),(0x8105,null),(0x80B8,null),(0xC001,100),(0x80A1,null),(0xC001,14),(0xC001,100),(0x8105,null),
        (0xC001,100),(0x8039,null),(0xC001,14),(0xC001,101),(0x8105,null),(0x8039,null),(0x80B8,null),(0xC001,4),(0xC001,1),(0x80C4,null),
        (0xC001,0),(0xC001,1),(0x80C2,null),
    };
    static readonly (ushort, int?)[] JordanGuard =
    {
        (0xC001,7322),(0x80BF,null),(0xC001,4),(0x80CA,null),(0xC001,4),(0x8037,null),(0xC001,7),(0x80C1,null),(0xC001,1),(0x8033,null),
        (0x803F,null),(0x80BF,null),(0xC001,4),(0x80AA,null),(0xC001,36),(0x8037,null),(0x803F,null),(0x802F,null),(0xC001,7312),(0x800D,null),
        (0xC001,0),(0xC001,14),(0x8005,null),
    };
    static readonly (ushort, int?)[] JordanTraining =
    {
        (0x802B,null),(0xC001,213),(0xC001,106),(0xC001,50),(0x8120,null),(0xC001,600),(0x8136,null),(0xC001,600),(0x8137,null),(0xC001,8),
        (0xC001,60),(0xC001,60),(0xC001,10),(0x803B,null),(0x803B,null),(0x803B,null),(0x80FC,null),(0x80BF,null),(0xC001,4),(0xC001,10),
        (0x813C,null),(0xC001,7),(0xC001,1),(0x80C2,null),
    };
    static readonly (ushort, int?)[] JordanOffer =
    {
        (0x802B,null),(0xC001,213),(0xC001,103),(0x811E,null),(0xC001,4),(0xC001,213),(0xC001,104),(0xC001,16),(0xC001,50),(0x8121,null),
    };

    /// <summary>Verifies the village scripts against the audited spans (ArroyoPrologueScriptAudit); throws on any change.</summary>
    public static ArroyoQuestProfile Create(MapDocument village, Func<string, GameResource> read)
    {
        ArgumentNullException.ThrowIfNull(village); ArgumentNullException.ThrowIfNull(read);
        if (village.Source.Sha256 is not (ArroyoRewardProfile.MapHash or ArroyoRewardProfile.RpuMapHash) || village.Prefix.Header.MapIndex != 4)
            throw new InvalidDataException("Arroyo quests are audited for the Vanilla and RPU arvillag.map only.");
        static void Span(IntProgram program, int start, (ushort, int?)[] expected)
        {
            var found = program.Instructions.Where(i => i.Offset >= start).Take(expected.Length).ToArray();
            if (found.FirstOrDefault()?.Offset != start || !found.Select(i => (i.Opcode, i.OperandBits)).SequenceEqual(expected))
                throw new InvalidDataException($"{program.Source.Path} evidence changed at {start}.");
        }
        IntProgram well = IntProgram.Read(read(WellProgram)), jordan = IntProgram.Read(read(JordanProgram));
        if (village.Source.Sha256 == ArroyoRewardProfile.RpuMapHash)
        {
            if (well.Source is not { Size: 808, Sha256: RpuWellHash } || jordan.Source is not { Size: 8352, Sha256: RpuJordanHash }
                || well.Procedures.Single(p => p.Name == "use_skill_on_p_proc").BodyOffset != 362
                || jordan.Procedures[14].Name != "Node003" || jordan.Procedures[12].Name != "Node001")
                throw new InvalidDataException("Unknown RPU Arroyo quest script profile.");
            Span(well, 364, RpuWellSpan); Span(jordan, 5770, RpuJordanGuard); Span(jordan, 8206, RpuJordanTraining); Span(jordan, 8102, RpuJordanOffer);
            if (!village.ScriptBindings.Any(b => b.Program.Path == WellProgram) || !village.ScriptBindings.Any(b => b.Program.Path == JordanProgram))
                throw new InvalidDataException("arvillag no longer binds the audited well or Jordan scripts.");
            return new ArroyoQuestProfile(rpu: true);
        }
        if (well.Source is not { Size: 2682, Sha256: WellHash } || jordan.Source is not { Size: 9684, Sha256: JordanHash })
            throw new InvalidDataException("Unknown Arroyo quest script profile.");
        if (well.Procedures.Single(p => p.Name == "use_skill_on_p_proc").BodyOffset != 2326
            || jordan.Procedures[16].Name != "Node003" || jordan.Procedures[14].Name != "Node001")
            throw new InvalidDataException("Arroyo quest procedures moved.");
        Span(well, 2328, WellSpan);
        Span(jordan, 7226, JordanGuard);
        Span(jordan, 9514, JordanTraining);
        Span(jordan, 9410, JordanOffer);
        if (!village.ScriptBindings.Any(b => b.Program.Path == WellProgram) || !village.ScriptBindings.Any(b => b.Program.Path == JordanProgram))
            throw new InvalidDataException("arvillag no longer binds the audited well or Jordan scripts.");
        return new ArroyoQuestProfile();
    }
    internal static ArroyoQuestProfile Synthetic() => new();
}

public sealed partial class WorldSession
{
    /// <summary>The source-verified quest profile; without it the village quests stay unavailable.</summary>
    private Func<MapDocument, ArroyoQuestProfile>? _questProfile;
    private SavedArroyoQuests? _quests;
    private MapDocument? _questProfileMap;
    private ArroyoQuestProfile? _questProfileCached;
    public SavedArroyoQuests? ArroyoQuests => _quests;
    public bool WellRepaired => _quests?.WellRepaired == true;
    /// <summary>Jordan trained the dude: through the ported talk (saved flag) or his own talk_p_proc's Node003 (LVAR 7 = 1).</summary>
    public bool JordanTrained => LegacyJordanTrained || JordanSid() is int sid
        && ScriptVariable(IntVariableScope.ScriptLocal, ArroyoQuestProfile.JordanTrainedLocal, ArroyoQuestProfile.VillageMap, sid) == 1;
    /// <summary>The ported talk's training, whose +10 Melee the saved flag carries (the INT's goes to the script skill points).</summary>
    private bool LegacyJordanTrained => _quests?.JordanTrained == true;
    private int? JordanSid() => _areas.TryGetValue(ArroyoQuestProfile.VillageMap, out var village)
        && village.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == ArroyoQuestProfile.JordanProgram) is { } binding ? binding.Sid : null;
    private int QuestExperience => WellRepaired ? ArroyoQuestProfile.WellExperience : 0;
    /// <summary>critter_mod_skill on the dude (CE skillAddForce): free points, halved for a tagged skill, which doubles them.</summary>
    private int[] QuestSkillPoints
    {
        get
        {
            var points = _scriptSkillPoints.ToArray();
            if (LegacyJordanTrained) points[ArroyoQuestProfile.JordanSkill] += Character.IsTagged(ArroyoQuestProfile.JordanSkill)
                ? ArroyoQuestProfile.JordanPoints / 2 : ArroyoQuestProfile.JordanPoints;
            return points;
        }
    }
    private ArroyoQuestProfile? VillageQuests()
    {
        if (_questProfile == null || !_areas.TryGetValue(4, out var village)) return null;
        if (ReferenceEquals(_questProfileMap, village.Map)) return _questProfileCached;
        ArroyoQuestProfile? profile;
        try { profile = _questProfile(village.Map); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException or ArgumentException) { profile = null; }
        _questProfileMap = village.Map; _questProfileCached = profile;
        return profile;
    }
    private MapObject? ScriptedObject(string key, string program)
    {
        if (CurrentMap != 4) return null;
        var binding = Current.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == program);
        if (binding == null) return null;
        return Current.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Sid == binding.Sid && o.Header.Elevation == Location.Elevation);
    }
    /// <summary>The scripted object the skill applies to, if any (the Skilldex targeting cursor asks this first).</summary>
    public bool SupportsSkillOn(int skill, string key) => skill == CharacterSkill.Repair
        && (ScriptedObject(key, ArroyoQuestProfile.WellProgram) != null || ToxicGenerator is { } generator && generator.Key == key && generator.Header.Elevation == Location.Elevation);

    /// <summary>
    /// The Skilldex used on an object (CE actionUseSkill → use_skill_on_p_proc). The well takes Repair with no roll: once,
    /// 100 XP and the repaired description (aswell MVAR 4). The player must stand next to it.
    /// </summary>
    public PrologueSkillUseResult UseSkillOn(int skill, string key, bool moving, ICombatRandom? random = null)
    {
        if (moving) return new(PrologueSkillUseStatus.Busy);
        if (InCombat) return new(PrologueSkillUseStatus.InCombat);
        if (ToxicGenerator is { } generator && generator.Key == key)
            return skill == CharacterSkill.Repair ? RepairToxicGenerator(generator, moving, random) : new(PrologueSkillUseStatus.NotSupported);
        MapObject? well = ScriptedObject(key, ArroyoQuestProfile.WellProgram);
        if (well == null) return new(Current.Map.AllObjects.Any(o => o.Key == key) ? PrologueSkillUseStatus.NotSupported : PrologueSkillUseStatus.NoTarget);
        if (skill != ArroyoQuestProfile.WellSkill) return new(PrologueSkillUseStatus.NotSupported);
        if (FalloutGrid.Distance(Location.Hex, well.Header.Tile) > 1) return new(PrologueSkillUseStatus.TooFar);
        if (VillageQuests() is not { } profile) return new(PrologueSkillUseStatus.UnverifiedSource);
        if (WellRepaired) return new(PrologueSkillUseStatus.AlreadyDone, MessageId: ArroyoQuestProfile.WellRepairedMessage);
        _quests = (_quests ?? new SavedArroyoQuests(profile.Fingerprint)) with { Profile = profile.Fingerprint, WellRepaired = true };
        GainExperience(ArroyoQuestProfile.WellExperience); TempleRevision++;
        return new(PrologueSkillUseStatus.Ready, ArroyoQuestProfile.WellExperience, ArroyoQuestProfile.WellRepairedMessage);
    }

    public MapObject? Jordan => CurrentMap == 4 && Current.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == ArroyoQuestProfile.JordanProgram) is { } b
        ? Current.Map.AllObjects.FirstOrDefault(o => o.Header.Sid == b.Sid) : null;

    /// <summary>acjordan talk_p_proc's guard: the offer (Node002) needs IN 4+, Melee 36+ and no earlier training.</summary>
    public JordanTrainingStatus CanTrainWithJordan(bool moving)
    {
        if (moving) return JordanTrainingStatus.Busy;
        if (InCombat) return JordanTrainingStatus.InCombat;
        if (Jordan == null) return JordanTrainingStatus.NoJordan;
        if (VillageQuests() == null) return JordanTrainingStatus.UnverifiedSource;
        if (JordanTrained) return JordanTrainingStatus.AlreadyTrained;
        PlayerCharacter sheet = Sheet;
        return sheet.Effective.Intelligence < ArroyoQuestProfile.JordanMinimumIntelligence || sheet.Skill(ArroyoQuestProfile.JordanSkill) < ArroyoQuestProfile.JordanMinimumMelee
            ? JordanTrainingStatus.Refused : JordanTrainingStatus.Ready;
    }

    /// <summary>Node002 "Sure." → Node003: 8 game hours pass (time acts as in a rest), then +10 Melee and LVAR 7 = 1.</summary>
    public JordanTrainingStatus TrainWithJordan(bool moving)
    {
        JordanTrainingStatus status = CanTrainWithJordan(moving);
        if (status != JordanTrainingStatus.Ready) return status;
        var profile = VillageQuests()!;
        AdvanceTime(ArroyoQuestProfile.JordanTicks);
        _quests = (_quests ?? new SavedArroyoQuests(profile.Fingerprint)) with { Profile = profile.Fingerprint, JordanTrained = true };
        TempleRevision++;
        return JordanTrainingStatus.Ready;
    }

    private void ResetQuests() => _quests = null;
    private SavedArroyoQuests? CaptureQuests() => _quests is { WellRepaired: false, JordanTrained: false } ? null : _quests;
    private void RestoreQuests(SavedArroyoQuests? saved)
    {
        _quests = null;
        if (saved == null) return;
        if (!saved.WellRepaired && !saved.JordanTrained) throw new InvalidDataException("Checkpoint quest block records nothing.");
        if (!_enteredMaps.Contains(4) || VillageQuests() is not { } profile || saved.Profile != profile.Fingerprint)
            throw new InvalidDataException("Checkpoint Arroyo quests require the verified village they happened in.");
        _quests = saved;
    }
}
