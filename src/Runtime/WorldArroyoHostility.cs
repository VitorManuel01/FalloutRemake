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
/// <item><see cref="FleesWhenWronged"/>: acvillgr runs from the dude while LVAR 5 == 2 or LVAR 6 == 1 and it sees him; only
/// otherwise its GVAR 7 branch attacks.</item>
/// <item>every rule attacks while GVAR 7 (the village is hostile) is 1 — damage_p_proc sets it when the dude hurts one of them.
/// ahhakun checks it only outside map 127.</item>
/// </list>
/// <see cref="Packet"/> and <see cref="Team"/> are the critter_add_trait values of its map_enter_p_proc.
/// </summary>
public sealed record ArroyoHostilityRule(string Program, bool AttacksWhenCaught, bool FleesWhenWronged, int? SkipMap, int Packet, int Team);

public static class ArroyoHostilityProfile
{
    public const int CaughtVariable = 5, WrongedVariable = 6, EnemyGlobal = 7, Caught = 2, Calm = 1;
    private const int Any = int.MinValue;
    private static readonly (ushort, int?)[] Attack =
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
    };
    // ahhakun: if (cur_map_index == 127) { …the temple… } else <EnemyBranch>
    private static readonly (ushort, int?)[] HakuninBranch = { (0x802B, null), (0xC001, Any), (0x8101, null), (0xC001, 127), (0x8033, null), (0x802F, null) };
    // map_enter_p_proc: critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_AI_PACKET, P); critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_TEAM_NUM, T)
    private static readonly (ushort, int?)[] Traits =
    {
        (0x802B, null), (0xC001, 0), (0xC001, 25), (0x8013, null), (0x80BC, null), (0xC001, 1), (0xC001, 6), (0xC001, Any), (0x8102, null), (0x801A, null),
        (0x80BC, null), (0xC001, 1), (0xC001, 5), (0xC001, Any), (0x8102, null), (0x801A, null),
    };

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
        if (critter < 0 || enter < 0 || Match(program, enter, Traits) is not { } traits) return null;
        int packet = traits[7].OperandBits!.Value, team = traits[13].OperandBits!.Value;
        if (team == 0) return null;
        string path = program.Source.Path;
        if (Match(program, critter, CaughtBranch) != null) return new(path, true, false, null, packet, team);
        if (Match(program, critter, FleeBranch) is { } flee && Match(program, flee[1].OperandBits!.Value, EnemyBranch) != null)
            return new(path, false, true, null, packet, team);
        if (Match(program, critter, HakuninBranch) is { } temple && Match(program, temple[1].OperandBits!.Value, EnemyBranch) != null)
            return new(path, false, false, 127, packet, team);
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
        var binding = area.Map.ScriptBindings.FirstOrDefault(b => b.Sid == critter.Header.Sid);
        if (binding == null || profile.SkillProgram(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) return null;
        if (!_hostilityRules.TryGetValue(program.Source.Path, out var rule)) _hostilityRules[program.Source.Path] = rule = ArroyoHostilityProfile.Verify(program);
        // The Elder's inventory belongs to the quest (BeginSteal reserves it); she keeps out of fights here too.
        return rule == null || map == 4 && ArroyoElderSource.Match(area.Map)?.Key == critter.Key ? null : (rule, program);
    }

    /// <summary>A critter that takes part in fights through a verified Arroyo script or as a spawned argarden gecko.</summary>
    private bool ScriptCombatant(int map, MapObject critter) => HostilityRule(map, critter) != null || SpawnedCritter(map, critter.Key) != null;

    /// <summary>Its critter_p_proc would attack the dude now (sight is checked by the caller, as FindEncounter does).</summary>
    private bool ScriptHostile(int map, MapObject critter)
    {
        if (SpawnedCritter(map, critter.Key) is { } spawned) return spawned.Pid == ArroyoGeckoProfile.ToughPid || spawned.Provoked;
        if (HostilityRule(map, critter) is not { Rule: var rule }) return false;
        int[] locals = LocalBlock(map, critter.Header.Sid) ?? Array.Empty<int>();
        int caught = locals.ElementAtOrDefault(ArroyoHostilityProfile.CaughtVariable), wronged = locals.ElementAtOrDefault(ArroyoHostilityProfile.WrongedVariable);
        if (rule.AttacksWhenCaught && caught == ArroyoHostilityProfile.Caught) return true;
        if (rule.FleesWhenWronged && (caught == ArroyoHostilityProfile.Caught || wronged == 1)) return false;
        return rule.SkipMap != map && GlobalValue(ArroyoHostilityProfile.EnemyGlobal) == 1;
    }

    /// <summary>Attacks the dude when it sees him: the encounter creatures, then the script-driven critters.</summary>
    private bool HostileCritter(int map, MapObject critter) => EncounterPids.Contains(critter.Header.Pid) || ScriptHostile(map, critter);

    /// <summary>Living script critters of the elevation that are not hostile: they enter a fight passive (CE puts every critter in it).</summary>
    private string[] PassiveCritters(int map, int elevation, ICollection<string> taken)
    {
        if (!_areas.TryGetValue(map, out var area) || area.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == elevation) is not { } layer) return Array.Empty<string>();
        var hexes = new HashSet<int>();
        var keys = new List<string>();
        foreach (MapObject o in layer.Objects.Select(o => EffectiveObject(map, o)).Where(o => !taken.Contains(o.Key) && HexNavigation.Valid(o.Header.Tile)
                     && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(map, o.Key) && ScriptCombatant(map, o) && !ScriptHostile(map, o))
                     .OrderBy(o => o.Key, StringComparer.Ordinal))
            if (hexes.Add(o.Header.Tile)) keys.Add(o.Key);
        return keys.ToArray();
    }

    /// <summary>The instance the fight reads: the script's map_enter team and AI packet, a spawned gecko's own values.</summary>
    private (MapObject Source, AiPacket? Packet)? ScriptCombatSource(int map, MapObject source)
    {
        if (SpawnedCritter(map, source.Key) != null) return (source, Packet(ArroyoGeckoProfile.Packet));
        if (HostilityRule(map, source) is not { Rule: var rule }) return null;
        var state = new Dictionary<string, int>(source.State) { ["team"] = rule.Team, ["aiPacket"] = rule.Packet };
        return (source with { State = state }, Packet(rule.Packet));
    }

    /// <summary>The script ran attack_complex: set_local_var(5, 1) first, so the next sight does not start another fight.</summary>
    private void MarkScriptAttack(int map, MapObject critter)
    {
        if (HostilityRule(map, critter) is not { Rule.AttacksWhenCaught: true } || LocalBlock(map, critter.Header.Sid)?.ToArray() is not { } locals
            || locals.ElementAtOrDefault(ArroyoHostilityProfile.CaughtVariable) != ArroyoHostilityProfile.Caught) return;
        locals[ArroyoHostilityProfile.CaughtVariable] = ArroyoHostilityProfile.Calm;
        _scriptLocals[(map, critter.Header.Sid)] = locals;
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
        foreach (CombatEvent e in session.Log.Skip(_fightLogCursor))
        {
            switch (e)
            {
                case AttackResolved { AttackerId: "player", Damage: > 0 } a: hit.Add(a.TargetId); break;
                case StrayHit { AttackerId: "player", Damage: > 0 } s: hit.Add(s.TargetId); break;
                case BurstFired { AttackerId: "player" } b:
                    if (b.MainHits > 0) hit.Add(b.TargetId);
                    hit.AddRange(b.Others.Where(o => o.Damage > 0).Select(o => o.TargetId)); break;
            }
        }
        _fightLogCursor = session.Log.Count;
        var roots = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
        foreach (string key in hit.Where(k => k != "player"))
        {
            if (!roots.TryGetValue(key, out MapObject? critter)) continue;
            if (SpawnedCritter(CurrentMap, key) is { Provoked: false } gecko) { SetSpawnedCritter(gecko with { Provoked = true }); continue; }
            if (HostilityRule(CurrentMap, critter) is { Program: var program } && program.Procedures.Any(p => p.Name == "damage_p_proc"))
                RunCritterProc(critter, program, "damage_p_proc");
        }
        foreach (CombatantState c in session.Combatants.Where(c => c.Passive && c.Alive))
            if (c.WhoHitMe != null || roots.TryGetValue(c.Id, out MapObject? source) && ScriptHostile(CurrentMap, EffectiveObject(CurrentMap, source))) c.Passive = false;
    }

    /// <summary>Runs one procedure of a verified critter script through the bounded interpreter; effects apply only when it halts.</summary>
    private bool RunCritterProc(MapObject critter, IntProgram program, string procedure)
    {
        if (ScriptProfile() is not { } profile) return false;
        var talk = new ScriptTalk(this, profile, critter, program);
        talk.Machine.Start(procedure);
        if (talk.Machine.Stop != IntDialogueStop.Halted || talk.Commit() != null) return false;
        _deathLines.AddRange(talk.Lines);
        return true;
    }

    /// <summary>destroy_p_proc of a verified Arroyo critter that died on the current map (karma, the kill counters).</summary>
    private void RunScriptDeath(int map, string key)
    {
        if (map != CurrentMap || Current.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } critter
            || HostilityRule(map, critter) is not { Program: var program } || !program.Procedures.Any(p => p.Name == "destroy_p_proc")) return;
        RunCritterProc(critter, program, "destroy_p_proc");
    }
}
