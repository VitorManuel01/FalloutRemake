using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>Outcome of the Traps skill on a trapped door: the door.msg lines and the XP it gave.</summary>
public enum DoorTrapStatus { Ready, NoDoor, TooFar, Busy, InCombat }
public sealed record DoorTrapResult(DoorTrapStatus Status, string[] Lines, int Experience = 0);

/// <summary>
/// KLA-001 slice 38 (door protocol extended with the user's authorization, 27/11/2026): Vic's door in Downtown, the RPU
/// kivicdor.int (<see cref="TemplateDoorProfile.VicDoorProgram"/>), handled from its bytecode with door.msg (list 13). Its locals:
/// 0 the trap (0 armed), 1 noticed, 4 the Lockpick XP given, 5 the trap-finding XP given.
/// <list type="bullet">
/// <item>start (every map load): obj_lock.</item>
/// <item>use_p_proc with the trap armed: roll_vs_skill(source, Traps, 0); a success notices it (LVAR 1 = 1, msg 204), a failure
/// sets it off (Damage_Critter: random(10, 20) to the dude, msgs 166/167, LVAR 0 = 1). With the trap off, a locked door says
/// 203 and an unlocked one opens.</item>
/// <item>use_skill_on_p_proc with Traps: with the trap armed, Disarm_Traps rolls Traps 0; a success with LVAR 1 = 0 finds it
/// (LVAR 1 = 1, msg 194, 25 XP once by LVAR 5), with LVAR 1 = 1 disarms it (LVAR 0 = 1, msg 196); a failure says 195 before
/// it is found and "&lt;name&gt; fails to disarm the trap." (202) after. With the trap off: 195.</item>
/// <item>Lockpick: Unlock_Lock at -20 (DoorSession), 45 XP once by LVAR 4.</item>
/// </list>
/// Prying, lockpick items, relocking and setting a trap with explosives stay outside.
/// </summary>
public sealed partial class WorldSession
{
    private readonly List<string> _doorLines = new();
    /// <summary>The door.msg lines a handled door script printed since the last call.</summary>
    public string[] TakeDoorLines() { var lines = _doorLines.ToArray(); _doorLines.Clear(); return lines; }

    private (MapObject Door, int Sid)? VicDoor(int map)
    {
        if (map != PrologueWorldMap.Downtown || !_areas.TryGetValue(map, out WorldArea? area)) return null;
        var pair = area.Doors.TemplateDoors.FirstOrDefault(p => p.Value.Script.Program == TemplateDoorProfile.VicDoorProgram);
        if (pair.Key == null || area.Map.FindObject(pair.Key) is not { } door) return null;
        return (door, door.Header.Sid);
    }

    private int VicLocal(int index) => VicDoor(PrologueWorldMap.Downtown) is { } vic
        ? LocalBlock(PrologueWorldMap.Downtown, vic.Sid)?.ElementAtOrDefault(index) ?? 0 : 0;
    private void SetVicLocal(int index, int value)
    {
        if (VicDoor(PrologueWorldMap.Downtown) is not { } vic) return;
        int[] block = (LocalBlock(PrologueWorldMap.Downtown, vic.Sid) ?? throw new InvalidOperationException("Vic's door has no locals.")).ToArray();
        block[index] = value;
        _scriptLocals[(PrologueWorldMap.Downtown, vic.Sid)] = block;
    }

    /// <summary>Hooks Downtown's door session to Vic's door script (its trap and its once-only XP).</summary>
    private void BindVicDoor(DoorSession doors)
    {
        doors.TrapUse = key => VicDoorUse(key);
        doors.PickAward = (key, award) =>
        {
            if (VicLocal(4) != 0) return 0;
            SetVicLocal(4, 1);
            _scriptExperience += award; GainExperience(award);
            _doorLines.Add(ScriptProfile()!.Message(13, 170));
            return award;
        };
    }

    /// <summary>start at a map load: the door locks again; its trap follows LVAR 0.</summary>
    private void LoadVicDoor()
    {
        if (VicDoor(PrologueWorldMap.Downtown) is not { } vic) return;
        var doors = _areas[PrologueWorldMap.Downtown].Doors;
        doors.SetTemplateTrapArmed(vic.Door.Key, VicLocal(0) == 0);
        if (CurrentMap == PrologueWorldMap.Downtown) doors.RelockOnLoad();
    }

    private string DoorMsg(int id) => ScriptProfile()!.Message(13, id);

    private SkillCheckResult VicTrapsRoll() => PercentileSkillCheck.Roll(Math.Clamp(Sheet.Skill(CharacterSkill.Traps), 0, 300), 0,
        Sheet.CriticalChance, false, () => ScriptRandom(1, 100));

    // use_p_proc with the trap armed.
    private DoorUseStatus VicDoorUse(string key)
    {
        if (VicLocal(0) != 0) return DoorUseStatus.ScriptRequired;
        if (VicTrapsRoll().Outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess)
        {
            SetVicLocal(1, 1);
            _doorLines.Add(DoorMsg(204));
            return DoorUseStatus.Ready;
        }
        SetOffVicTrap(key);
        return DoorUseStatus.Ready;
    }

    // Damage_Critter: random(10, 20) to the source (critter_heal with the negative amount), LVAR 0 = 1.
    private void SetOffVicTrap(string key)
    {
        int damage = ScriptRandom(10, 20);
        _doorLines.Add(DoorMsg(166) + damage + DoorMsg(167));
        _playerDamage = Math.Min(MaxHitPoints, _playerDamage + damage);
        SetVicLocal(0, 1);
        _areas[PrologueWorldMap.Downtown].Doors.SetTemplateTrapArmed(key, false);
    }

    /// <summary>The Traps skill on Vic's door (use_skill_on_p_proc, skill 11): find, then disarm, its trap.</summary>
    public DoorTrapResult UseTrapsOnDoor(string key, bool moving)
    {
        if (VicDoor(CurrentMap) is not { } vic || vic.Door.Key != key) return new(DoorTrapStatus.NoDoor, Array.Empty<string>());
        if (InCombat) return new(DoorTrapStatus.InCombat, Array.Empty<string>());
        if (moving) return new(DoorTrapStatus.Busy, Array.Empty<string>());
        if (vic.Door.Header.Elevation != Location.Elevation || FalloutGrid.Distance(Location.Hex, vic.Door.Header.Tile) != 1)
            return new(DoorTrapStatus.TooFar, Array.Empty<string>());
        if (VicLocal(0) != 0) return new(DoorTrapStatus.Ready, new[] { DoorMsg(195) });
        int xp = Experience;
        var lines = new List<string>();
        SkillCheckResult roll = VicTrapsRoll();
        if (roll.Outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess)
        {
            if (VicLocal(1) == 0)
            {
                SetVicLocal(1, 1);
                lines.Add(DoorMsg(194));
                if (VicLocal(5) == 0)
                {
                    SetVicLocal(5, 1);
                    _scriptExperience += 25; GainExperience(25);
                    lines.Add(ScriptProfile()!.Message(14, 100) + 25 + ScriptProfile()!.Message(14, 101));
                }
            }
            else
            {
                SetVicLocal(0, 1);
                _areas[CurrentMap].Doors.SetTemplateTrapArmed(key, false);
                lines.Add(DoorMsg(196));
            }
        }
        else if (roll.Outcome == SkillRollOutcome.CriticalFailure) { SetOffVicTrap(key); lines.AddRange(TakeDoorLines()); }
        else lines.Add(VicLocal(1) == 0 ? DoorMsg(195) : Character.Name + DoorMsg(202));
        return new(DoorTrapStatus.Ready, lines.ToArray(), Experience - xp);
    }
}
