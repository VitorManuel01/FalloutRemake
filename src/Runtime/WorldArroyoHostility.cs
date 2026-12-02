using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// What an Arroyo NPC's critter_p_proc does about the dude, read from its verified bytecode:
/// <list type="bullet">
/// <item><see cref="AttacksWhenCaught"/>: <c>if (LVAR 5 == 2 and obj_can_see_obj(self, dude)) { set_local_var(5, 1); attack(dude) }</c>
/// — pickup_p_proc writes LVAR 5 = 2 when the dude is caught stealing (acwarior, acfist, aceric, acmorlis, acnagor, acmynoc, acjordan).</item>
/// <item><see cref="FleesWhenWronged"/>: acvillgr runs from the dude while LVAR 5 == 2 or LVAR 6 == 1 and it sees him
/// (set_local_var(5, 1), then a run of random(3,10) hexes away from him); its GVAR 7 branch follows the flight (no else).</item>
/// <item>every rule attacks while GVAR 7 (the village is hostile) is 1 — damage_p_proc sets it when the dude hurts one of them.
/// ahhakun checks it only outside map 127.</item>
/// </list>
/// <see cref="Packet"/> and <see cref="Team"/> are the critter_add_trait values of its map_enter_p_proc.
/// </summary>
/// <param name="CaughtProcedure">A procedure the caught branch calls between set_local_var(5, 1) and the attack (Cameron's Node013 float).</param>
/// <param name="EnemyGlobal">Its critter_p_proc attacks while GVAR 7 is 1 (Vanilla's actemvil has no such branch).</param>
public sealed record ArroyoHostilityRule(string Program, bool AttacksWhenCaught, bool FleesWhenWronged, int? SkipMap, int Packet, int Team,
    string? CaughtProcedure = null, bool EnemyGlobal = true);

public static class ArroyoHostilityProfile
{
    public const int CaughtVariable = 5, WrongedVariable = 6, EnemyGlobal = 7, Caught = 2, Calm = 1;
    internal const int Any = int.MinValue;
    internal static readonly (ushort, int?)[] Attack =
        { (0x80BF, null), (0xC001, 0), (0xC001, 1), (0xC001, 0), (0xC001, 0), (0xC001, 30000), (0xC001, 0), (0xC001, 0), (0x80D0, null) };
    private static readonly (ushort, int?)[] EnemyBranch =
        new (ushort, int?)[] { (0xC001, Any), (0xC001, EnemyGlobal), (0x80C5, null), (0xC001, 1), (0x8033, null), (0x802F, null) }.Concat(Attack).ToArray();
    // if (LVAR 5 == 2 && obj_can_see_obj(self_obj, dude_obj)) { set_local_var(5, 1); attack_complex(dude_obj, …) }
    private static readonly (ushort, int?)[] CaughtBranch =
        new (ushort, int?)[] { (0x802B, null), (0xC001, Any), (0xC001, CaughtVariable), (0x80C1, null), (0xC001, Caught), (0x8033, null),
            (0x80BC, null), (0x80BF, null), (0x80DC, null), (0x803E, null), (0x802F, null), (0xC001, CaughtVariable), (0xC001, Calm), (0x80C2, null) }
        .Concat(Attack).Concat(EnemyBranch).ToArray();
    // acvillgr: if ((LVAR 5 == 2 || LVAR 6 == 1) && obj_can_see_obj(self_obj, dude_obj)) { set_local_var(5, 1); …flee… } else <EnemyBranch>
    private static readonly (ushort, int?)[] FleeBranch =
    {
        (0x802B, null), (0xC001, Any), (0xC001, CaughtVariable), (0x80C1, null), (0xC001, Caught), (0x8033, null), (0xC001, WrongedVariable),
        (0x80C1, null), (0xC001, 1), (0x8033, null), (0x803F, null), (0x80BC, null), (0x80BF, null), (0x80DC, null), (0x803E, null), (0x802F, null),
        (0xC001, CaughtVariable), (0xC001, Calm), (0x80C2, null),
        // if (tile_distance_objs(self, dude) < 8 || obj_can_see_obj(self, dude)) if (anim_busy(self) == 0) {
        //   g10 = rotation_to_tile(dude tile, self tile); animate_move_obj_to_tile(self, tile_num_in_direction(self tile, g10, random(3,10)), run);
        //   g10 = (g10 + 1) % 6; while (anim_busy(self) == 0 && g10 != rotation_to_tile(dude tile, self tile)) { debug_msg; the same run; g10 = (g10 + 1) % 6 } }
        (0xC001,4080),(0x80BC,null),(0x80BF,null),(0x80D3,null),(0xC001,8),(0x8037,null),(0x80BC,null),(0x80BF,null),(0x80DC,null),(0x803F,null),
        (0x802F,null),(0xC001,4080),(0x80BC,null),(0x80E7,null),(0xC001,0),(0x8033,null),(0x802F,null),(0x80BF,null),(0x80D4,null),(0x80BC,null),
        (0x80D4,null),(0x814C,null),(0xC001,10),(0x8013,null),(0x80BC,null),(0x80BC,null),(0x80D4,null),(0xC001,10),(0x8012,null),(0xC001,3),
        (0xC001,10),(0x80B4,null),(0x80D5,null),(0xC001,1),(0x80CE,null),(0xC001,10),(0x8012,null),(0xC001,1),(0x8039,null),(0xC001,6),
        (0x803D,null),(0xC001,10),(0x8013,null),(0xC001,4080),(0x80BC,null),(0x80E7,null),(0xC001,0),(0x8033,null),(0xC001,10),(0x8012,null),
        (0x80BF,null),(0x80D4,null),(0x80BC,null),(0x80D4,null),(0x814C,null),(0x8034,null),(0x803E,null),(0x8030,null),(0x9001,Any),(0xC001,10),
        (0x8012,null),(0x8039,null),(0x8154,null),(0x80BC,null),(0x80BC,null),(0x80D4,null),(0xC001,10),(0x8012,null),(0xC001,3),(0xC001,10),
        (0x80B4,null),(0x80D5,null),(0xC001,1),(0x80CE,null),(0xC001,10),(0x8012,null),(0xC001,1),(0x8039,null),(0xC001,6),(0x803D,null),
        (0xC001,10),(0x8013,null),(0xC001,3948),(0x8004,null),
    };
    public const int FleeMin = 3, FleeMax = 10;
    // RPU (rpu.dat): the GVAR 7 branch also asks for sight — if (global_var(7) == 1 && obj_can_see_obj(self, dude)) attack.
    private static readonly (ushort, int?)[] EnemyBranchRpu =
        new (ushort, int?)[] { (0xC001, Any), (0xC001, EnemyGlobal), (0x80C5, null), (0xC001, 1), (0x8033, null), (0x80BC, null), (0x80BF, null), (0x80DC, null),
            (0x803E, null), (0x802F, null) }.Concat(Attack).ToArray();
    private static readonly (ushort, int?)[] CaughtHead =
        { (0xC001, Any), (0xC001, CaughtVariable), (0x80C1, null), (0xC001, Caught), (0x8033, null), (0x80BC, null), (0x80BF, null), (0x80DC, null),
          (0x803E, null), (0x802F, null), (0xC001, CaughtVariable), (0xC001, Calm), (0x80C2, null) };
    private static readonly (ushort, int?)[] CaughtBranchRpu = CaughtHead.Concat(Attack).Concat(EnemyBranchRpu).ToArray();
    // RPU ahhakun: if (cur_map_index == 127) { …the dream… } else if (obj_can_see_obj(self, dude)) { if (GVAR 7 == 1) attack
    // else …the theft warnings (map 4's MVAR 0: 1, 3 → float 12:300, 5 → float 12:301 and LVAR 5 = 2)…; if (LVAR 5 == 2) { LVAR 5 = 1; attack } }
    private static readonly (ushort, int?)[] HakuninSightRpu =
        new (ushort, int?)[] { (0xC001, Any), (0x80BC, null), (0x80BF, null), (0x80DC, null), (0x802F, null), (0xC001, Any), (0xC001, EnemyGlobal), (0x80C5, null),
            (0xC001, 1), (0x8033, null), (0x802F, null) }.Concat(Attack).ToArray();
    // …and inside the same sight block: if (LVAR 5 == 2) { set_local_var(5, 1); attack_complex(dude_obj, …) } (no second sight check).
    private static readonly (ushort, int?)[] HakuninCaughtRpu =
        new (ushort, int?)[] { (0xC001, Any), (0xC001, CaughtVariable), (0x80C1, null), (0xC001, Caught), (0x8033, null), (0x802F, null),
            (0xC001, CaughtVariable), (0xC001, Calm), (0x80C2, null) }.Concat(Attack).ToArray();
    // ahhakun: if (cur_map_index == 127) { …the temple… } else <EnemyBranch>
    private static readonly (ushort, int?)[] HakuninBranch = { (0x802B, null), (0xC001, Any), (0x8101, null), (0xC001, 127), (0x8033, null), (0x802F, null) };
    // map_enter_p_proc: critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_TEAM_NUM (6), T); critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_AI_PACKET (5), P)
    private static readonly (ushort, int?)[] Traits =
    {
        (0x802B, null), (0xC001, 0), (0xC001, Any), (0x8013, null), (0x80BC, null), (0xC001, 1), (0xC001, 6), (0xC001, Any), (0x8102, null), (0x801A, null),
        (0x80BC, null), (0xC001, 1), (0xC001, 5), (0xC001, Any), (0x8102, null), (0x801A, null),
    };

    // acbrahmn damage_p_proc (RPU and Vanilla): if (source_obj == dude_obj) set_global_var(7, 1); return.
    private static readonly (ushort, int?)[] BrahminDamage =
    {
        (0x802B, null), (0xC001, Any), (0x80BD, null), (0x80BF, null), (0x8033, null), (0x802F, null), (0xC001, EnemyGlobal), (0xC001, 1),
        (0x80C6, null), (0xC001, 0), (0x800D, null),
    };

    /// <summary>The Arroyo brahmin's damage_p_proc is exactly <see cref="BrahminDamage"/> (the jump lands on its return).</summary>
    internal static bool VerifyBrahminDamage(IntProgram program) =>
        program.Procedures.FirstOrDefault(p => p.Name == "damage_p_proc") is { } proc
        && Match(program, proc.BodyOffset, BrahminDamage) is { } found && found[1].OperandBits == found[9].Offset;

    /// <summary>The instructions from <paramref name="start"/> match <paramref name="pattern"/> (Any = any operand); null when not.</summary>
    internal static IntInstruction[]? Match(IntProgram program, int start, (ushort Op, int? Arg)[] pattern)
    {
        var found = program.Instructions.SkipWhile(i => i.Offset < start).Take(pattern.Length).ToArray();
        if (found.Length != pattern.Length || found[0].Offset != start) return null;
        for (int i = 0; i < pattern.Length; i++)
            if (found[i].Opcode != pattern[i].Op || (pattern[i].Arg != Any && found[i].OperandBits != pattern[i].Arg)
                || pattern[i].Arg == Any && found[i].OperandBits == null) return null;
        return found;
    }

    /// <summary>The rule a verified Arroyo NPC program follows, or null when its critter_p_proc or map_enter_p_proc differ.</summary>
    public static ArroyoHostilityRule? Verify(IntProgram program)
    {
        int Body(string name) => program.Procedures.FirstOrDefault(p => p.Name == name)?.BodyOffset ?? -1;
        int critter = Body("critter_p_proc"), enter = Body("map_enter_p_proc");
        if (critter < 0 || enter < 0) return null;
        // The first critter_add_trait sets trait 6 (OBJECT_TEAM_NUM), the second trait 5 (OBJECT_AI_PACKET). RPU's acklint
        // pushes one more value (its procedure local) before them, so the two calls are sought among the first instructions.
        int team, packet;
        if (Match(program, enter, Traits) is { } traits) { team = traits[7].OperandBits!.Value; packet = traits[13].OperandBits!.Value; }
        else if (program.Instructions.SkipWhile(i => i.Offset < enter).Take(8).Select(i => Match(program, i.Offset, Traits[4..])).FirstOrDefault(m => m != null) is { } tail)
        { team = tail[3].OperandBits!.Value; packet = tail[9].OperandBits!.Value; }
        else return null;
        if (team == 0) return null;
        string path = program.Source.Path;
        if (Match(program, critter, CaughtBranch) != null) return new(path, true, false, null, packet, team);
        if (Match(program, critter, FleeBranch) is { } flee && Match(program, flee[1].OperandBits!.Value, EnemyBranch) != null)
            return new(path, false, true, null, packet, team);
        if (Match(program, critter, HakuninBranch) is { } temple && Match(program, temple[1].OperandBits!.Value, EnemyBranch) != null)
            return new(path, false, false, 127, packet, team);
        if (VerifyCameron(program, critter, path, packet, team) is { } cameron) return cameron;
        return VerifyRpu(program, critter, path, packet, team);
    }

    // actemvil (Vanilla and RPU): if (LVAR 13 == 1) attack (the duel) else if (LVAR 5 == 2 and obj_can_see_obj(self, dude))
    // { set_local_var(5, 1); call Node013 (float_msg(self, message_str(749, 160), 8)); attack } [RPU: else if (GVAR 7 == 1 and
    // obj_can_see_obj(self, dude)) attack] else …the greeting and the departure…
    private static readonly (ushort, int?)[] DuelHead =
        new (ushort, int?)[] { (0x802B, null), (0xC001, 0), (0xC001, Any), (0xC001, 13), (0x80C1, null), (0xC001, 1), (0x8033, null), (0x802F, null) }.Concat(Attack).ToArray();
    private static readonly (ushort, int?)[] CaughtCall =
        CaughtHead.Concat(new (ushort, int?)[] { (0xC001, Any), (0x800D, null), (0xC001, 0), (0xC001, Any), (0x8005, null), (0x801A, null) }).Concat(Attack).ToArray();
    // Node013: float_msg(self_obj, message_str(<its msg list>, 160), 8).
    private static readonly (ushort, int?)[] FloatLine =
        { (0x802B, null), (0x80BC, null), (0xC001, Any), (0xC001, 160), (0x8105, null), (0xC001, 8), (0x810A, null) };

    private static ArroyoHostilityRule? VerifyCameron(IntProgram program, int critter, string path, int packet, int team)
    {
        if (path != "scripts/actemvil.int" || Match(program, critter, DuelHead) is not { } duel || duel[2].OperandBits != duel[^1].Offset + duel[^1].Length
            || Match(program, duel[2].OperandBits!.Value, CaughtCall) is not { } caught) return null;
        int procIndex = caught[16].OperandBits!.Value;
        if (program.Procedures.ElementAtOrDefault(procIndex) is not { Name: "Node013" } called || Match(program, called.BodyOffset, FloatLine) == null) return null;
        int after = caught[0].OperandBits!.Value;
        bool enemy = Match(program, after, EnemyBranchRpu) != null;
        return new(path, true, false, null, packet, team, called.Name, enemy);
    }

    /// <summary>
    /// RPU's shapes (recompiled, sight added to the GVAR 7 branch): the caught branch at the head of critter_p_proc (or after
    /// RPU Morlis's flint watch); acvillgr's flight head with its sighted GVAR 7 branch after it (the flight itself is
    /// Vanilla's: rotation_to_tile, random(3,10) runs, one direction per failed start); ahhakun's map 127 dream, then
    /// sight → GVAR 7 attack, the theft warnings and LVAR 5 == 2 → attack (RPU makes Hakunin attack a caught thief).
    /// </summary>
    private static ArroyoHostilityRule? VerifyRpu(IntProgram program, int critter, string path, int packet, int team)
    {
        if (!ScriptDialogueProfile.RpuPrograms.Values.Concat(ScriptDialogueProfile.RpuSkillPrograms.Values).Concat(ScriptDialogueProfile.RpuOptionalPrograms.Values).Concat(ScriptDialogueProfile.RpuOnlyPrograms.Values)
                .Any(v => v.Sha256 == program.Source.Sha256)) return null;
        var body = program.Instructions.SkipWhile(i => i.Offset < critter).TakeWhile((i, n) => n == 0 || i.Opcode != 0x802B).ToArray();
        if (body.Length == 0 || body[0].Opcode != 0x802B) return null;
        if (body.Skip(1).Any(i => Match(program, i.Offset, CaughtBranchRpu) != null)) return new(path, true, false, null, packet, team);
        if (Match(program, body[1].Offset, FleeBranch.Skip(1).Take(18).ToArray()) is { } flee && Match(program, flee[0].OperandBits!.Value, EnemyBranchRpu) != null)
            return new(path, false, true, null, packet, team);
        if (Match(program, critter, HakuninBranch) is { } temple && Match(program, temple[1].OperandBits!.Value, HakuninSightRpu) != null
            && body.Any(i => Match(program, i.Offset, HakuninCaughtRpu) != null))
            return new(path, true, false, 127, packet, team);
        return null;
    }
}

/// <summary>
/// PRL-02 hostility in Arroyo: a dude caught stealing (pickup_p_proc, LVAR 5 = 2) is attacked on sight by the NPCs whose
/// critter_p_proc says so; hurting any of them runs its damage_p_proc (GVAR 7 = 1) and the whole village turns on him; a
/// death runs destroy_p_proc (karma). As in CE every other verified critter of the elevation is part of the fight, standing
/// passive until it is hit or turns hostile. Only verified programs take part (<see cref="ArroyoHostilityProfile"/>).
/// </summary>
public sealed partial class WorldSession
{
    private readonly Dictionary<string, ArroyoHostilityRule?> _hostilityRules = new(StringComparer.OrdinalIgnoreCase);
    private int _fightLogCursor;

    private (ArroyoHostilityRule Rule, IntProgram Program)? HostilityRule(int map, MapObject critter)
    {
        if (critter.Header.Pid >> 24 != 1 || critter.Header.Sid == -1 || !_areas.TryGetValue(map, out var area) || ScriptProfile() is not { } profile) return null;
        var binding = area.Map.FindScriptBinding(critter.Header.Sid);
        if (binding == null || profile.SkillProgram(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) return null;
        if (!_hostilityRules.TryGetValue(program.Source.Path, out var rule)) _hostilityRules[program.Source.Path] = rule = ArroyoHostilityProfile.Verify(program);
        // The Elder (ahelder) fights like the rest (GVAR 7, damage_p_proc, destroy_p_proc); only theft on her stays reserved (BeginSteal).
        return rule == null ? null : (rule, program);
    }

    /// <summary>
    /// An Arroyo brahmin (acbrahmn, audited RPU or Vanilla program) whose damage_p_proc turns the village hostile when the dude
    /// hurts it. It joins fights as any passive critter (<see cref="PassiveCritters"/>); only its damage_p_proc is run here.
    /// </summary>
    private IntProgram? ArroyoBrahminProgram(int map, MapObject critter)
    {
        if (critter.Header.Pid >> 24 != 1 || critter.Header.Sid == -1 || !_areas.TryGetValue(map, out var area) || ScriptProfile() is not { } profile) return null;
        var binding = area.Map.FindScriptBinding(critter.Header.Sid);
        if (binding?.Program.Path != VillageWanderProfile.BrahminProgram || profile.SkillProgram(binding.Program.Path) is not { } program
            || program.Source.Sha256 != binding.Program.Sha256) return null;
        return ArroyoHostilityProfile.VerifyBrahminDamage(program) ? program : null;
    }

    /// <summary>A critter that takes part in fights through a verified Arroyo script or as a spawned argarden gecko.</summary>
    private bool ScriptCombatant(int map, MapObject critter) => HostilityRule(map, critter) != null
        || KlamathCombatant(map, critter) != null || TownsfolkRule(map, critter) != null || SpawnedCritter(map, critter.Key) != null
        || GrazingActor(map, critter) == KlamathGrazing.Actor.Brahmin || KlamathRat(map, critter) != KlamathRats.Actor.Other
        || KlamathGecko(map, critter) != KlamathGeckos.Script.Other || IsKlamathSentry(map, critter) || IsCanyonRobot(map, critter);

    private (KlamathMerchants.CombatRule Rule, IntProgram Program)? KlamathCombatant(int map, MapObject critter) =>
        _areas.TryGetValue(map, out var area) ? KlamathCombatant(area.Map, critter) : null;

    private (KlamathMerchants.CombatRule Rule, IntProgram Program)? KlamathCombatant(MapDocument map, MapObject critter)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map.Prefix.Header.MapIndex) || critter.Header.Pid >> 24 != 1 || critter.Header.Sid == -1
            || map.ScriptBindings.FirstOrDefault(b => b.Sid == critter.Header.Sid) is not { } binding
            || ScriptProfile()?.Program(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256
            || KlamathMerchants.Combat(program, map.Prefix.Header.MapIndex) is not { } rule) return null;
        return (rule, program);
    }

    /// <summary>Critters whose script ran attack_complex on the dude out of combat (not saved: CE starts that fight at once).</summary>
    internal readonly HashSet<(int Map, string Key)> _scriptAttackers = new();

    /// <summary>Its critter_p_proc would attack the dude now (sight is checked by the caller, as FindEncounter does).</summary>
    private bool ScriptHostile(int map, MapObject critter)
    {
        if (_scriptAttackers.Contains((map, critter.Key))) return true;
        if (SpawnedCritter(map, critter.Key) is { } spawned) return !spawned.Unscripted && (spawned.Pid == ArroyoGeckoProfile.ToughPid || spawned.Provoked);
        if (KlamathRat(map, critter) != KlamathRats.Actor.Other) return true;
        if (KlamathGecko(map, critter) != KlamathGeckos.Script.Other || IsKlamathSentry(map, critter)) return true;
        if (IsCanyonRobot(map, critter)) return CanyonRobotArmed;
        if (KlamathCombatant(map, critter) is { Rule: var merchant })
            return merchant.HostilityGlobal >= 0 ? GlobalValue(merchant.HostilityGlobal) == 1
                : LocalBlock(map, critter.Header.Sid)?.ElementAtOrDefault(ArroyoHostilityProfile.CaughtVariable) == ArroyoHostilityProfile.Caught;
        if (TownsfolkRule(map, critter) is { Rule: var folk }) return TownsfolkAttacks(map, critter, folk);
        if (HostilityRule(map, critter) is not { Rule: var rule }) return false;
        int[] locals = LocalBlock(map, critter.Header.Sid) ?? Array.Empty<int>();
        int caught = locals.ElementAtOrDefault(ArroyoHostilityProfile.CaughtVariable);
        if (rule.AttacksWhenCaught && caught == ArroyoHostilityProfile.Caught) return true;
        // acvillgr's flight (UpdateVillageFlight) has no else: its GVAR 7 attack runs after it all the same.
        return rule.EnemyGlobal && rule.SkipMap != map && GlobalValue(ArroyoHostilityProfile.EnemyGlobal) == 1;
    }

    /// <summary>Attacks the dude when it sees him: the encounter creatures, then the script-driven critters.</summary>
    private bool HostileCritter(int map, MapObject critter) =>
        !_companionEquipment.ContainsKey((map, critter.Key)) && (EncounterPids.Contains(critter.Header.Pid) || ScriptHostile(map, critter));

    /// <summary>True when a MAP critter was authored already dead (0 HP or Dead result flag), e.g., Klamath slaughterhouse or Canyon bodies.</summary>
    private static bool IsPreexistingDeadCritter(MapObject o) =>
        o.State.GetValueOrDefault("hp", 1) <= 0 || (o.State.GetValueOrDefault("results") & (int)DamageFlags.Dead) != 0;

    /// <summary>Living critters of the elevation that are not hostile: they enter a fight passive (CE puts every critter in it so any mob or NPC can be targeted and attacked).</summary>
    private string[] PassiveCritters(int map, int elevation, ICollection<string> taken)
    {
        if (!_areas.TryGetValue(map, out var area) || area.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == elevation) is not { } layer) return Array.Empty<string>();
        var hexes = new HashSet<int>();
        var keys = new List<string>();
        // The party joins as allies (PartyCombatants): Smoke's team 0 comes from party_add at run time, not from the
        // MAP's state, so without this he would also be listed passive and the fight would hold him twice.
        var party = map == CurrentMap ? PartyMembers().Select(m => m.Key).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        foreach (MapObject o in layer.Objects.Select(o => EffectiveObject(map, o)).Where(o => !taken.Contains(o.Key)
                     && !party.Contains(o.Key)
                     && (o.Header.Pid >> 24) == 1
                     && !_companionEquipment.ContainsKey((map, o.Key)) && !SulikAwayFromHome(map, o.Key)
                     && !IsSmileyCombatant(map, o.Key) && !(IsCaveSmiley(map, o) && SmileyRescued)
                     && HexNavigation.Valid(o.Header.Tile) && (o.Header.Flags & HexNavigation.Hidden) == 0
                     && !IsCorpse(map, o.Key) && !IsPreexistingDeadCritter(o)
                     && o.State.GetValueOrDefault("team", 1) != 0
                     && !HostileCritter(map, o)
                     && area.Map.Prototypes.Any(p => p.Pid == o.Header.Pid))
                     .OrderBy(o => o.Key, StringComparer.Ordinal))
            if (hexes.Add(o.Header.Tile)) keys.Add(o.Key);
        return keys.ToArray();
    }

    /// <summary>The instance the fight reads: the script's map_enter team and AI packet, a spawned gecko's own values.</summary>
    private (MapObject Source, AiPacket? Packet)? ScriptCombatSource(int map, MapObject source)
    {
        if (SpawnedCritter(map, source.Key) is { } spawned) return (source, spawned.Unscripted ? null : Packet(ArroyoGeckoProfile.Packet));
        (int Team, int Packet)? traits = IsKlamathSentry(map, source) ? (KlamathSentry.Team, source.State["aiPacket"])
            : IsCanyonRobot(map, source) ? (KlamathCanyon.Team, KlamathCanyon.Packet)
            : KlamathGecko(map, source) != KlamathGeckos.Script.Other ? (KlamathGeckos.Team, KlamathGeckos.Packet)
            : GrazingActor(map, source) switch
        {
            KlamathGrazing.Actor.Scorpion => (4, 8),
            KlamathGrazing.Actor.Brahmin => (2, 6),
            _ => KlamathRat(map, source) switch
            {
                KlamathRats.Actor.Keeng => (KlamathRats.Team, KlamathRats.KeengPacket),
                KlamathRats.Actor.Rat => (KlamathRats.Team, KlamathRats.RatPacket),
                _ => KlamathCombatant(map, source) is { Rule: var merchant } ? (merchant.Team, merchant.Packet)
                    : TownsfolkRule(map, source) is { Rule: var folk } ? (folk.Team, folk.Packet)
                    : HostilityRule(map, source) is { Rule: var rule } ? (rule.Team, rule.Packet) : null,
            },
        };
        if (traits is not { } combat) return null;
        var state = new Dictionary<string, int>(source.State) { ["team"] = combat.Team, ["aiPacket"] = combat.Packet };
        return (source with { State = state }, Packet(combat.Packet));
    }

    /// <summary>The script ran attack_complex: set_local_var(5, 1) first, so the next sight does not start another fight.</summary>
    private void MarkScriptAttack(int map, MapObject critter)
    {
        if (IsCanyonRobot(map, critter)) { SetCanyonRobotState(1); return; }
        if (TownsfolkRule(map, critter) is { Rule: var folk })
        {
            // kcbob & co. set LVAR c = 1, Sullivan LVAR v = 1, before attack_complex; the bar girls, Jenny and Sally set nothing.
            if (KlamathTownsfolkProfile.AttackMark(folk) is int mark and >= 0 && LocalBlock(map, critter.Header.Sid)?.ToArray() is { } marked && mark < marked.Length)
            { marked[mark] = KlamathTownsfolkProfile.Calm; _scriptLocals[(map, critter.Header.Sid)] = marked; }
            return;
        }
        bool respondsLocally = HostilityRule(map, critter) is { Rule.AttacksWhenCaught: true }
            || KlamathCombatant(map, critter) is { Rule.HostilityGlobal: < 0 };
        if (!respondsLocally || LocalBlock(map, critter.Header.Sid)?.ToArray() is not { } locals
            || locals.ElementAtOrDefault(ArroyoHostilityProfile.CaughtVariable) != ArroyoHostilityProfile.Caught) return;
        locals[ArroyoHostilityProfile.CaughtVariable] = ArroyoHostilityProfile.Calm;
        _scriptLocals[(map, critter.Header.Sid)] = locals;
        // Cameron's caught branch calls Node013 (his float, actemvil.msg 160) before attack_complex.
        if (HostilityRule(map, critter) is { Rule.CaughtProcedure: { } called, Program: var program } && map == CurrentMap)
            RunTownsfolkRemark(critter, program, called);
    }

    /// <summary>
    /// The player's blows since the last look (CE runs damage_p_proc on every damage, the killing blow included): each
    /// verified critter hit runs its damage_p_proc, a hit gecko is provoked (acgecko LVAR 0 = 1), and passive combatants
    /// whose script now attacks join the fight.
    /// </summary>
    private void ProcessFightDamage(CombatSession session)
    {
        if (!ReferenceEquals(session, _activeFight) || session.Log.Count < _fightLogCursor) return;
        var hit = new List<string>();
        var blasted = new List<string>();
        foreach (CombatEvent e in session.Log.Skip(_fightLogCursor))
        {
            switch (e)
            {
                // A blast's survivors: _report_explosion's reactionSetValue(-3), no damage_p_proc (the explosion is the source).
                case ExplosionTriggered x: blasted.AddRange(x.Hits.Where(h => h.HitPoints > 0 && h.TargetId != "player").Select(h => h.TargetId)); break;
                case AttackResolved { AttackerId: "player", Damage: > 0 } a: hit.Add(a.TargetId); break;
                case StrayHit { AttackerId: "player", Damage: > 0 } s: hit.Add(s.TargetId); break;
                case WeaponExploded { AttackerId: "player" } w: hit.AddRange(w.Hits.Where(h => h.Damage > 0).Select(h => h.TargetId)); break;
                case BurstFired { AttackerId: "player" } b:
                    if (b.MainHits > 0) hit.Add(b.TargetId);
                    hit.AddRange(b.Others.Where(o => o.Damage > 0).Select(o => o.TargetId)); break;
            }
        }
        _fightLogCursor = session.Log.Count;
        var roots = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
        foreach (string key in blasted.Distinct(StringComparer.Ordinal))
            if (roots.TryGetValue(key, out MapObject? survivor)) ReactToDude(CurrentMap, survivor);
        foreach (string key in hit.Where(k => k != "player"))
        {
            if (!roots.TryGetValue(key, out MapObject? critter)) continue;
            if (SpawnedCritter(CurrentMap, key) is { Provoked: false, Unscripted: false } gecko) { SetSpawnedCritter(gecko with { Provoked = true }); continue; }
            var program = KlamathCombatant(CurrentMap, critter)?.Program ?? TownsfolkRule(CurrentMap, critter)?.Program
                ?? HostilityRule(CurrentMap, critter)?.Program ?? SmileyProgram(CurrentMap, critter) ?? ArroyoBrahminProgram(CurrentMap, critter);
            if (program != null && program.Procedures.Any(p => p.Name == "damage_p_proc"))
                RunCritterProc(critter, program, "damage_p_proc");
            StandHitBrahmin(CurrentMap, key);
        }
        foreach (CombatantState c in session.Combatants.Where(c => c.Passive && c.Alive))
        {
            if (c.WhoHitMe != null) { c.Passive = false; continue; }
            if (!roots.TryGetValue(c.Id, out MapObject? source) || !ScriptHostile(CurrentMap, source)) continue;
            if (KlamathCombatant(CurrentMap, source) != null || TownsfolkRule(CurrentMap, source) != null)
            {
                var player = session.Combatants.First(a => a.IsPlayer);
                var observer = source with { Header = source.Header with { Tile = c.Hex, Rotation = c.Rotation } };
                if (!player.Alive || !CritterSight.Sees(observer, c.Perception, player.Hex,
                        Current.Doors.Navigation(c.Elevation), session.PlayerSneak, session.SightWalls)) continue;
                MarkScriptAttack(CurrentMap, observer);
                c.WhoHitMe = player.Id;
            }
            c.Passive = false;
        }
    }

    /// <summary>
    /// acvillgr critter_p_proc's flight for the current position (CE runs it every few ticks; the walker calls it per hex): a
    /// villager that caught the dude (LVAR 5 == 2) or was hurt by him (LVAR 6 == 1) and sees him sets LVAR 5 = 1 and runs
    /// random(3,10) hexes away, from the direction dude→villager on, turning one direction at a time while no run can start
    /// (anim_busy stays 0 when CE finds no path). The villager stands at the run's end; the run (flag 1, running) is recorded
    /// for the presentation (<see cref="TakeCritterRuns"/>).
    /// Returns the keys of the villagers that ran.
    /// </summary>
    public string[] UpdateVillageFlight()
    {
        if (InCombat || _talk != null || _steal != null || Current.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == Location.Elevation) is not { } layer) return Array.Empty<string>();
        HexNavigation navigation = Current.Doors.Navigation(Location.Elevation);
        var fled = new List<string>();
        foreach (MapObject villager in layer.Objects.Select(o => EffectiveObject(CurrentMap, o)).Where(o => HexNavigation.Valid(o.Header.Tile)
                     && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, o.Key)).OrderBy(o => o.Key, StringComparer.Ordinal).ToArray())
        {
            // acvillgr's LVAR 5 / 6, or a fleeing Klamath townsfolk's LVAR c / h (kcitizen, kchild, the customers: 4 / 5).
            (int Caught, int Wronged)? vars = HostilityRule(CurrentMap, villager) is { Rule.FleesWhenWronged: true }
                ? (ArroyoHostilityProfile.CaughtVariable, ArroyoHostilityProfile.WrongedVariable)
                : TownsfolkRule(CurrentMap, villager) is { Rule: { Reaction: KlamathTownsfolkReaction.Flees } folk } ? (folk.Variable, folk.SecondVariable) : null;
            if (vars is not var (caughtVar, wrongedVar) || LocalBlock(CurrentMap, villager.Header.Sid)?.ToArray() is not { } locals
                || locals.ElementAtOrDefault(caughtVar) != ArroyoHostilityProfile.Caught && locals.ElementAtOrDefault(wrongedVar) != 1
                || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == villager.Header.Pid) is not { } prototype
                || !CritterSight.Sees(villager, CritterSight.Perception(CritterPrototypeData.Read(prototype)), Location.Hex, navigation, Sneak)) continue;
            locals[caughtVar] = ArroyoHostilityProfile.Calm;
            _scriptLocals[(CurrentMap, villager.Header.Sid)] = locals; TempleRevision++;
            var occupied = layer.Objects.Select(o => EffectiveObject(CurrentMap, o)).Where(o => o.Key != villager.Key && o.Header.Pid >> 24 == 1 && !IsDefeated(CurrentMap, o.Key)
                && (o.Header.Flags & (HexNavigation.Hidden | HexNavigation.NoBlock)) == 0).Select(o => o.Header.Tile).Append(Location.Hex).ToHashSet();
            bool Blocked(int t) => !navigation.Walkable(t) || navigation.IsHazard(t) || occupied.Contains(t);
            int away = OriginalStraightPath.RotationTo(Location.Hex, villager.Header.Tile), direction = away;
            do
            {
                int target = OriginalPathfinder.TileInDirection(villager.Header.Tile, direction, ScriptRandom(ArroyoHostilityProfile.FleeMin, ArroyoHostilityProfile.FleeMax));
                if (target != villager.Header.Tile && OriginalPathfinder.FindPath(villager.Header.Tile, target, Blocked) is { Length: > 0 } steps)
                {
                    int hp = villager.State.TryGetValue("hp", out int stored) ? stored : DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
                    DamageFlags crippled = _survivors.TryGetValue((CurrentMap, villager.Key), out SurvivingCritter? before) ? before.Crippled : DamageFlags.None;
                    _survivors[(CurrentMap, villager.Key)] = new SurvivingCritter(CurrentMap, villager.Key, villager.Header.Pid, villager.Header.Elevation, target, hp, steps[^1], crippled);
                    RecordCritterRun(villager.Key, villager.Header.Tile, steps, running: true, leavesAtEnd: false);
                    fled.Add(villager.Key);
                    break;
                }
                direction = (direction + 1) % 6;
            } while (direction != away);
        }
        return fled.ToArray();
    }

    /// <summary>Runs one procedure of a verified critter script through the bounded interpreter; effects apply only when it halts.</summary>
    private bool RunCritterProc(MapObject critter, IntProgram program, string procedure, bool sourceIsDude = true, int? map = null)
    {
        if (ScriptProfile() is not { } profile) return false;
        if (!map.HasValue || map.Value == CurrentMap) UpdateMorlisFlintWatch();
        var talk = new ScriptTalk(this, profile, critter, program, sourceIsDude: sourceIsDude,
            merchantDeath: procedure == "destroy_p_proc" && KlamathCombatant(map ?? CurrentMap, critter) != null, map: map);
        talk.Machine.Start(procedure);
        if (talk.Machine.Stop != IntDialogueStop.Halted || talk.Commit() != null) return false;
        _deathLines.AddRange(talk.Lines);
        return true;
    }

    /// <summary>destroy_p_proc of a verified Arroyo critter that died on the current map (karma, the kill counters).</summary>
    private void RunScriptDeath(int map, string key, bool sourceIsDude)
    {
        if (map != CurrentMap || Current.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } critter) return;
        var merchant = KlamathCombatant(map, critter);
        bool canyonRobot = IsCanyonRobot(map, critter);
        var smiley = SmileyProgram(map, critter);
        var townsfolk = TownsfolkRule(map, critter)?.Program;
        var program = canyonRobot ? ScriptProfile()?.CanyonRobotProgram : merchant?.Program ?? smiley ?? townsfolk ?? HostilityRule(map, critter)?.Program;
        if (program != null && program.Procedures.Any(p => p.Name == "destroy_p_proc"))
            RunCritterProc(critter, program, "destroy_p_proc", merchant == null && !canyonRobot && smiley == null && townsfolk == null || sourceIsDude);
    }
}
