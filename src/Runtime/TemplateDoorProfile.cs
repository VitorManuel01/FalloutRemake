using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>A door script that follows the original lock-and-trap door template (zimtldor, ziwoddor, zilckdor, ksmalldr, kscvdoor...).</summary>
public sealed record TemplateDoorScript(string Program, int TrapVariable, int? FirstEntryVariable, int? LockVariable, bool StartsLocked,
    int? LockpickModifier = null, int? LockpickExperience = null)
{
    /// <summary>KLA-001 slice 38: its start procedure locks it at every map load (obj_lock), so picking it is not lasting.</summary>
    public bool RelocksOnLoad { get; init; }
    /// <summary>The variable use_p_proc sets when the dude notices the armed trap; set, an armed trap is handled (not refused).</summary>
    public int? NoticeVariable { get; init; }
    /// <summary>The variables that make the Lockpick XP and the trap-finding XP come once.</summary>
    public int? PickOnceVariable { get; init; }
    public int? FindOnceVariable { get; init; }
    public int FindExperience { get; init; }
}

/// <summary>One map instance of a template door after its map_enter_p_proc: whether it is locked and whether its trap is armed.</summary>
public sealed record TemplateDoorInstance(TemplateDoorScript Script, bool Locked, bool TrapArmed);

/// <summary>
/// KLA-001: recognises the original door template by the exact bytecode of use_p_proc and map_enter_p_proc (jump targets
/// relative to the procedure; only the variable numbers and the damage procedure may differ). Verified on the RPU and
/// Vanilla zimtldor/ziwoddor/zilckdor/ksmalldr/kscvdoor:
/// <list type="bullet">
/// <item>use_p_proc: with the trap variable at 0 (armed) the dude rolls Traps; otherwise a locked door shows message 203 and
/// overrides the use; an unlocked door opens or closes by the engine's default use.</item>
/// <item>map_enter_p_proc (flag variant): on the first entry (LVAR 3 == 0) LVAR 3 = 1, LVAR 0 = start lock (1 open, 0 locked),
/// LVAR 1 = 1 (trap off); then every entry locks the door when LVAR 0 == 0, unlocks it otherwise.</item>
/// <item>map_enter_p_proc (ziwoddor variant): unless a game is loading (metarule 22), the first entry (LVAR 2 == 0) sets LVAR 2 = 1
/// and LVAR 0 = 1 (trap off), and every entry unlocks the door.</item>
/// </list>
/// Relocking, keys, lockpick items, prying and an armed trap stay outside this profile: they keep refusing (ScriptRequired).
/// </summary>
public static class TemplateDoorProfile
{
    // T = trap variable, N = "trap noticed" variable, D = damage procedure index; J = jump target relative to the body.
    // G = the script variable that keeps the Traps roll (1 in the RPU, 20 in Vanilla).
    private const string UseBody = "802B 80BD #11 #0 80AC G 8013 J250 T 80C1 #0 8033 802F J156 G 8012 80AF 802F 80B9 N #1 80C2 #2 80BD 810E "
        + "J132 80BD 80BF 8033 802F #13 #204 8105 80B8 J148 8004 #13 #205 8105 80B8 J242 8004 J218 80BC 812D 802F 80B9 #13 #203 8105 80B8 "
        + "J208 800D #0 D 8005 801A J242 8004 J240 800D #0 D 8005 801A J280 8004 J280 80BC 812D 802F 80B9 #13 #203 8105 80B8 ";
    private const string Return = "#0 800D 8019 802A 8029 800C 801C 802A 8029 801C";
    private static readonly string[] Use = (UseBody + Return).Split(' ');
    // Vanilla adds a dead branch, if (0 == 1) { global 21 = source; add_timer_event(self, 10, 1) }: the auto-close never runs.
    private static readonly string[] UseVanilla = (UseBody + "J328 #0 #1 8033 802F 80BD #21 8013 80BC #10 #1 80F0 " + Return).Split(' ');
    // L = the lock value the first entry stores in LVAR 0.
    private static readonly string[] EnterFlag = ("802B J68 #3 80C1 #0 8033 802F #3 #1 80C2 #0 L 80C2 #1 #1 80C2 J104 #0 80C1 #0 8033 802F "
        + "80BC 812E J108 8004 80BC 812F #0 800D 8019 802A 8029 800C 801C 802A 8029 801C").Split(' ');
    private static readonly string[] EnterLoading = ("802B J92 #22 #0 810B #0 8033 802F J88 #2 80C1 #0 8033 802F #2 #1 80C2 80BC 812F #0 #1 80C2 "
        + "80BC 812F #0 800D 8019 802A 8029 800C 801C 802A 8029 801C").Split(' ');

    // Lockpick skill on the door (RPU template): use_skill_on_p_proc calls Unlock_Lock (U) while LVAR 0 == 0, else Set_Lock (S);
    // Unlock_Lock rolls Lockpick at M and calls Lockpick_Door (P): success sets LVAR 0 = 1, unlocks and gives X XP once (LVAR 5);
    // a critical failure jams the lock. Vanilla compiles these procedures differently (25 XP): its doors keep refusing lockpicks.
    private static readonly string[] UseSkill = ("802B #0 80FA #0 8031 J132 #0 8032 #9 8033 802F 80B9 J100 #0 80C1 #0 8033 802F J90 800D #0 U 8005 801A "
        + "J124 8004 J122 800D #0 S 8005 801A J274 8004 J274 #0 8032 #11 8033 802F 80B9 J214 #1 80C1 #0 8033 802F J204 800D #0 K 8005 801A "
        + "J274 8004 J252 80BD 80BF 8033 802F #13 #195 8105 80B8 J274 8004 80BD 80A4 #13 #200 8105 8039 80B8 " + Return).Split(' ');
    private static readonly string[] UnlockLock = ("802B 80BD #9 M 80AC #0 8013 J48 800D #0 P 8005 801A " + Return).Split(' ');
    private static readonly string[] LockpickDoor = ("802B J234 #0 8012 80AF 802F #0 #1 80C2 80BC 812F J76 80BD 80BF 8033 802F #13 #170 8105 80B8 J98 8004 "
        + "80BD 80A4 #13 #173 8105 8039 80B8 J226 #5 80C1 #0 8033 802F #5 #1 80C2 X 80A1 #14 #100 8105 X X #5 #0 80BF #50 80F3 803B 803B #100 "
        + "803C 8039 8039 #14 #101 8105 8039 80B8 J384 8004 J324 #0 8012 80B0 802F 80BC 814D J294 80BD 80BF 8033 802F #13 #171 8105 80B8 J316 "
        + "8004 80BD 80A4 #13 #174 8105 8039 80B8 J384 8004 J362 80BD 80BF 8033 802F #13 #172 8105 80B8 J384 8004 80BD 80A4 #13 #175 8105 "
        + "8039 80B8 " + Return).Split(' ');

    private static (int Modifier, int Experience)? Lockpick(IntProgram program)
    {
        var skill = new Dictionary<char, int>();
        var unlock = new Dictionary<char, int>();
        var door = new Dictionary<char, int>();
        string? Name(int index) => program.Procedures.FirstOrDefault(p => p.Index == index)?.Name;
        if (!Matches(program, "use_skill_on_p_proc", UseSkill, skill) || Name(skill['U']) != "Unlock_Lock"
            || !Matches(program, "Unlock_Lock", UnlockLock, unlock) || Name(unlock['P']) != "Lockpick_Door"
            || !Matches(program, "Lockpick_Door", LockpickDoor, door) || door['X'] <= 0) return null;
        return (unlock['M'], door['X']);
    }

    // KLA-001 slice 38: Vic's door (Downtown 18048), only in the RPU. Its use_p_proc is the template's, but start locks it
    // (obj_lock) at every map load, map_enter_p_proc is empty, and its lock is the door's own (obj_is_locked): Unlock_Lock at
    // -20 and 45 XP once (LVAR 4); Disarm_Traps finds the trap with 25 XP once (LVAR 5), then disarms it (LVAR 0 = 1).
    public const string VicDoorProgram = "scripts/kivicdor.int";
    public const int VicDoorSize = 8364;
    public const string VicDoorHash = "17456774D3519C02FC69AC465FCDA79220228EB043D55BAE0A69978E269A4547";

    public static TemplateDoorScript? Match(IntProgram program)
    {
        if (program.Source is { Path: VicDoorProgram, Size: VicDoorSize, Sha256: VicDoorHash })
            return new(program.Source.Path, 0, null, null, true, -20, 45)
                { RelocksOnLoad = true, NoticeVariable = 1, PickOnceVariable = 4, FindOnceVariable = 5, FindExperience = 25 };
        var wild = new Dictionary<char, int>();
        if (!Matches(program, "use_p_proc", Use, wild) && !Matches(program, "use_p_proc", UseVanilla, wild = new()) || wild['N'] != wild['T'] + 1) return null;
        var enter = new Dictionary<char, int>();
        if (Matches(program, "map_enter_p_proc", EnterFlag, enter) && enter['L'] is 0 or 1 && wild['T'] == 1)
            return Lockpick(program) is { } pick
                ? new(program.Source.Path, wild['T'], 3, 0, enter['L'] == 0, pick.Modifier, pick.Experience)
                : new(program.Source.Path, wild['T'], 3, 0, enter['L'] == 0);
        if (Matches(program, "map_enter_p_proc", EnterLoading, new()) && wild['T'] == 0)
            return new(program.Source.Path, wild['T'], 2, null, false);
        return null;
    }

    /// <summary>
    /// The state map_enter_p_proc leaves: the instance's local variables come from the MAP (all 0 when it stores none);
    /// a first entry applies the template's defaults, a later one (first-entry variable already set) keeps them.
    /// </summary>
    public static TemplateDoorInstance Enter(TemplateDoorScript script, MapDocument map, int sid)
    {
        int[] locals = Locals(map, sid);
        int Get(int index) => index < locals.Length ? locals[index] : 0;
        if (script.RelocksOnLoad) return new(script, true, Get(script.TrapVariable) == 0);
        if (script.LockVariable is int lockVariable)
        {
            bool first = Get(script.FirstEntryVariable!.Value) == 0;
            int lockValue = first ? (script.StartsLocked ? 0 : 1) : Get(lockVariable);
            int trap = first ? 1 : Get(script.TrapVariable);
            return new(script, lockValue == 0, trap == 0);
        }
        bool fresh = Get(script.FirstEntryVariable!.Value) == 0;
        return new(script, false, (fresh ? 1 : Get(script.TrapVariable)) == 0);
    }

    private static int[] Locals(MapDocument map, int sid)
    {
        MapScript? slot = map.ActiveScripts.FirstOrDefault(s => s.Sid == sid);
        if (slot == null || slot.LocalVariablesCount <= 0 || slot.LocalVariablesOffset < 0) return Array.Empty<int>();
        if (slot.LocalVariablesOffset + slot.LocalVariablesCount > map.Prefix.LocalVariables.Length)
            throw new System.IO.InvalidDataException("Door script local variables lie outside the MAP.");
        return map.Prefix.LocalVariables.Skip(slot.LocalVariablesOffset).Take(slot.LocalVariablesCount).ToArray();
    }

    private static bool Matches(IntProgram program, string name, string[] expected, Dictionary<char, int> wild)
    {
        IntProcedure? procedure = program.Procedures.FirstOrDefault(p => p.Name == name);
        if (procedure == null) return false;
        IntInstruction[] code = program.ProcedureInstructions(procedure.Index).ToArray();
        if (code.Length != expected.Length) return false;
        for (int i = 0; i < code.Length; i++)
        {
            IntInstruction ins = code[i];
            string token = expected[i];
            if (token[0] is 'J' or '#' or 'T' or 'N' or 'D' or 'L' or 'G' or 'U' or 'S' or 'K' or 'M' or 'P' or 'X')
            {
                if (ins.Opcode != 0xC001 || ins.OperandBits is not int value) return false;
                if (token[0] == 'J') { if (value - procedure.BodyOffset != int.Parse(token[1..])) return false; }
                else if (token[0] == '#') { if (value != int.Parse(token[1..])) return false; }
                else if (wild.TryGetValue(token[0], out int seen)) { if (seen != value) return false; }
                else wild[token[0]] = value;
            }
            else if (ins.Opcode != Convert.ToUInt16(token, 16) || ins.OperandBits != null) return false;
        }
        return true;
    }
}
