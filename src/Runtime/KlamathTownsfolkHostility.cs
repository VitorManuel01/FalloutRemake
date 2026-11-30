using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001: how a Downtown townsfolk script answers the dude, read from its pinned RPU copy (<see cref="KlamathTownsfolk"/>).
/// Every one of them sets its team and AI packet in map_enter_p_proc (critter_add_trait 6, then 5), and its damage_p_proc
/// marks GVAR 68 (the town turned on the dude; Yellow's only marks its own LVAR 6). The head of critter_p_proc is one of:
/// <list type="bullet">
/// <item><see cref="Flees"/> (kcitizen, kchild, kcbhcust, kcggcust): if ((LVAR c == 2 || LVAR h == 1) &amp;&amp; obj_can_see_obj(self,
/// dude)) { set_local_var(c, 1); …the run away… } — pickup_p_proc sets LVAR c = 2, damage_p_proc LVAR h = 1. The run is
/// acvillgr's (<see cref="ArroyoHostilityProfile.FleeMin"/>..<see cref="ArroyoHostilityProfile.FleeMax"/> hexes).</item>
/// <item><see cref="AttacksWhenCaught"/> (kcbob, kcardin, kcaldo, kcyellow, kctrapr): if (LVAR c == 2 &amp;&amp; sees) { set_local_var(c, 1);
/// attack_complex(dude) }.</item>
/// <item><see cref="AttacksWhenTownHostile"/> (kcbgirl, kcjenny): if ((GVAR 68 == 1 || GVAR 603 == 1 || LVAR v == 1) &amp;&amp; sees)
/// { if (critter_is_fleeing(self)) …the run away… else attack_complex(dude) }.</item>
/// <item><see cref="AttacksWhenHurt"/> (kcsally): the same with LVAR v == 1 alone.</item>
/// <item><see cref="AttacksWhenProvoked"/> (hcsulvan): if (LVAR v != 0 &amp;&amp; sees) { set_local_var(v, 1); the same choice }.</item>
/// </list>
/// critter_is_fleeing is CE's CRITTER_MANUEVER_FLEEING, which only _ai_run_away sets during a fight and map loading clears;
/// out of a fight it is taken as clear, so those critters attack.
/// </summary>
public sealed record KlamathTownsfolkRule(string Program, int Team, int Packet, KlamathTownsfolkReaction Reaction, int Variable, int SecondVariable = -1);

public enum KlamathTownsfolkReaction { Flees, AttacksWhenCaught, AttacksWhenTownHostile, AttacksWhenHurt, AttacksWhenProvoked }

public static class KlamathTownsfolkProfile
{
    public const int HostileGlobal = 68, GirlTheftGlobal = 603, Caught = 2, Calm = 1;
    const int Any = ArroyoHostilityProfile.Any;

    // obj_can_see_obj(self_obj, dude_obj) && …: if
    static readonly (ushort, int?)[] Sees = { (0x80BC, null), (0x80BF, null), (0x80DC, null), (0x803E, null), (0x802F, null) };
    // if (tile_distance_objs(self, dude) < 8 || obj_can_see_obj(self, dude)) if (anim_busy(self) == 0) {
    //   g = rotation_to_tile(dude tile, self tile); animate_move_obj_to_tile(self, tile_num_in_direction(self tile, g, random(3,10)), run);
    //   g = (g + 1) % 6; while (anim_busy(self) == 0 && g != rotation_to_tile(dude tile, self tile)) { debug_msg; the same run; g = (g + 1) % 6 } }
    static readonly (ushort, int?)[] RunAway =
    {
        (0xC001,Any),(0x80BC,null),(0x80BF,null),(0x80D3,null),(0xC001,8),(0x8037,null),(0x80BC,null),(0x80BF,null),(0x80DC,null),(0x803F,null),(0x802F,null),
        (0xC001,Any),(0x80BC,null),(0x80E7,null),(0xC001,0),(0x8033,null),(0x802F,null),
        (0x80BF,null),(0x80D4,null),(0x80BC,null),(0x80D4,null),(0x814C,null),(0xC001,Any),(0x8013,null),
        (0x80BC,null),(0x80BC,null),(0x80D4,null),(0xC001,Any),(0x8012,null),(0xC001,ArroyoHostilityProfile.FleeMin),(0xC001,ArroyoHostilityProfile.FleeMax),
        (0x80B4,null),(0x80D5,null),(0xC001,1),(0x80CE,null),
        (0xC001,Any),(0x8012,null),(0xC001,1),(0x8039,null),(0xC001,6),(0x803D,null),(0xC001,Any),(0x8013,null),
        (0xC001,Any),(0x80BC,null),(0x80E7,null),(0xC001,0),(0x8033,null),(0xC001,Any),(0x8012,null),(0x80BF,null),(0x80D4,null),(0x80BC,null),
        (0x80D4,null),(0x814C,null),(0x8034,null),(0x803E,null),(0x8030,null),
        (0x9001,Any),(0x9001,Any),(0x8039,null),(0x9001,Any),(0x8039,null),(0xC001,Any),(0x8012,null),(0x8039,null),(0x9001,Any),(0x8039,null),(0x8154,null),
        (0x80BC,null),(0x80BC,null),(0x80D4,null),(0xC001,Any),(0x8012,null),(0xC001,ArroyoHostilityProfile.FleeMin),(0xC001,ArroyoHostilityProfile.FleeMax),
        (0x80B4,null),(0x80D5,null),(0xC001,1),(0x80CE,null),
        (0xC001,Any),(0x8012,null),(0xC001,1),(0x8039,null),(0xC001,6),(0x803D,null),(0xC001,Any),(0x8013,null),(0xC001,Any),(0x8004,null),
    };
    // if (critter_is_fleeing(self)) { if (anim_busy(self) == 0) <RunAway> } else attack_complex(dude_obj, …)
    static readonly (ushort, int?)[] FleeOrAttack =
        new (ushort, int?)[] { (0xC001, Any), (0x80BC, null), (0x8151, null), (0x802F, null), (0xC001, Any), (0x80BC, null), (0x80E7, null), (0xC001, 0), (0x8033, null), (0x802F, null) }
        .Concat(RunAway).Concat(new (ushort, int?)[] { (0xC001, Any), (0x8004, null) }).Concat(ArroyoHostilityProfile.Attack).ToArray();
    static (ushort, int?)[] Var(int op, int value) => new (ushort, int?)[] { (0xC001, Any), (0x80C1, null), (0xC001, value), ((ushort)op, null) };
    static (ushort, int?)[] Set(int value) => new (ushort, int?)[] { (0xC001, Any), (0xC001, value), (0x80C2, null) };
    static (ushort, int?)[] Head(params (ushort, int?)[][] parts) => new (ushort, int?)[] { (0xC001, Any) }.Concat(parts.SelectMany(p => p)).ToArray();
    static readonly (ushort, int?)[] Or = { (0x803F, null) };

    static readonly (ushort, int?)[] FleeHead = Head(Var(0x8033, Caught), Var(0x8033, 1), Or, Sees, Set(Calm), RunAway);
    static readonly (ushort, int?)[] CaughtHead = Head(Var(0x8033, Caught), Sees, Set(Calm), ArroyoHostilityProfile.Attack);
    static readonly (ushort, int?)[] TownHead = Head(new (ushort, int?)[] { (0xC001, HostileGlobal), (0x80C5, null), (0xC001, 1), (0x8033, null),
        (0xC001, GirlTheftGlobal), (0x80C5, null), (0xC001, 1), (0x8033, null), (0x803F, null) }, Var(0x8033, 1), Or, Sees, FleeOrAttack);
    static readonly (ushort, int?)[] HurtHead = Head(Var(0x8033, 1), Sees, FleeOrAttack);
    static readonly (ushort, int?)[] ProvokedHead = Head(Var(0x8034, 0), Sees, Set(Calm), FleeOrAttack);

    /// <summary>The rule of a pinned townsfolk program, or null when its map_enter_p_proc or critter_p_proc head differ.</summary>
    public static KlamathTownsfolkRule? Verify(IntProgram program)
    {
        if (!Recognized(program.Source.Path)) return null;
        int Body(string name) => program.Procedures.FirstOrDefault(p => p.Name == name)?.BodyOffset ?? -1;
        int critter = Body("critter_p_proc"), enter = Body("map_enter_p_proc");
        if (critter < 0 || enter < 0 || Traits(program, enter) is not var (team, packet) || team == 0) return null;
        // kcbhcust/kcggcust start critter_p_proc with g5 = 0; the head follows.
        foreach (IntInstruction start in program.Instructions.SkipWhile(i => i.Offset <= critter).Take(4))
        {
            int at = start.Offset;
            if (ArroyoHostilityProfile.Match(program, at, FleeHead) is { } flee && flee[15].OperandBits == flee[1].OperandBits)
                return new(program.Source.Path, team, packet, KlamathTownsfolkReaction.Flees, flee[1].OperandBits!.Value, flee[5].OperandBits!.Value);
            if (ArroyoHostilityProfile.Match(program, at, CaughtHead) is { } caught && caught[10].OperandBits == caught[1].OperandBits)
                return new(program.Source.Path, team, packet, KlamathTownsfolkReaction.AttacksWhenCaught, caught[1].OperandBits!.Value);
            if (ArroyoHostilityProfile.Match(program, at, TownHead) is { } town)
                return new(program.Source.Path, team, packet, KlamathTownsfolkReaction.AttacksWhenTownHostile, town[10].OperandBits!.Value);
            if (ArroyoHostilityProfile.Match(program, at, ProvokedHead) is { } provoked && provoked[10].OperandBits == provoked[1].OperandBits)
                return new(program.Source.Path, team, packet, KlamathTownsfolkReaction.AttacksWhenProvoked, provoked[1].OperandBits!.Value);
            if (ArroyoHostilityProfile.Match(program, at, HurtHead) is { } hurt)
                return new(program.Source.Path, team, packet, KlamathTownsfolkReaction.AttacksWhenHurt, hurt[1].OperandBits!.Value);
        }
        return null;
    }

    /// <summary>The Downtown programs this profile reads: <see cref="KlamathTownsfolk.Programs"/> and Ardin's kcardin.</summary>
    public static bool Recognized(string path) => KlamathTownsfolk.Programs.Contains(path) || string.Equals(path, ScriptDialogueProfile.ArdinProgram, StringComparison.OrdinalIgnoreCase);

    /// <summary>map_enter_p_proc's critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_TEAM_NUM, T) then (…, OBJECT_AI_PACKET, P).</summary>
    static (int Team, int Packet)? Traits(IntProgram program, int enter)
    {
        var body = program.Instructions.SkipWhile(i => i.Offset < enter).TakeWhile((i, n) => n == 0 || i.Opcode != 0x802B).ToArray();
        int? Trait(int kind, int from) => Enumerable.Range(from, Math.Max(0, body.Length - from - 4)).Where(i => body[i].Opcode == 0x80BC
            && body[i + 1].OperandBits == 1 && body[i + 2].OperandBits == kind && body[i + 3].Opcode == 0xC001 && body[i + 4].Opcode == 0x8102)
            .Select(i => (int?)i).FirstOrDefault();
        if (Trait(6, 0) is not { } team || Trait(5, team + 5) is not { } packet) return null;
        return (body[team + 3].OperandBits!.Value, body[packet + 3].OperandBits!.Value);
    }

    /// <summary>critter_p_proc would attack the dude now (sight is the caller's).</summary>
    public static bool Attacks(KlamathTownsfolkRule rule, Func<int, int> local, Func<int, int> global) => rule.Reaction switch
    {
        KlamathTownsfolkReaction.AttacksWhenCaught => local(rule.Variable) == Caught,
        KlamathTownsfolkReaction.AttacksWhenTownHostile => global(HostileGlobal) == 1 || global(GirlTheftGlobal) == 1 || local(rule.Variable) == 1,
        KlamathTownsfolkReaction.AttacksWhenHurt => local(rule.Variable) == 1,
        KlamathTownsfolkReaction.AttacksWhenProvoked => local(rule.Variable) != 0,
        _ => false,
    };

    /// <summary>The local the head sets before it attacks (LVAR c = 1, or Sullivan's LVAR v = 1); -1 when it sets none.</summary>
    public static int AttackMark(KlamathTownsfolkRule rule) =>
        rule.Reaction is KlamathTownsfolkReaction.AttacksWhenCaught or KlamathTownsfolkReaction.AttacksWhenProvoked ? rule.Variable : -1;
}

public sealed partial class WorldSession
{
    private readonly Dictionary<string, KlamathTownsfolkRule?> _townsfolkRules = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A Klamath townsfolk critter whose pinned script passed <see cref="KlamathTownsfolkProfile.Verify"/>.</summary>
    private (KlamathTownsfolkRule Rule, IntProgram Program)? TownsfolkRule(int map, MapObject critter)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map) || critter.Header.Pid >> 24 != 1 || critter.Header.Sid == -1
            || !_areas.TryGetValue(map, out var area) || ScriptProfile() is not { } profile
            || area.Map.FindScriptBinding(critter.Header.Sid) is not { } binding || !KlamathTownsfolkProfile.Recognized(binding.Program.Path)
            || profile.Program(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) return null;
        if (!_townsfolkRules.TryGetValue(program.Source.Path, out var rule)) _townsfolkRules[program.Source.Path] = rule = KlamathTownsfolkProfile.Verify(program);
        return rule == null ? null : (rule, program);
    }

    private bool TownsfolkAttacks(int map, MapObject critter, KlamathTownsfolkRule rule)
    {
        int[] locals = LocalBlock(map, critter.Header.Sid) ?? Array.Empty<int>();
        return KlamathTownsfolkProfile.Attacks(rule, i => locals.ElementAtOrDefault(i), GlobalValue);
    }
}
