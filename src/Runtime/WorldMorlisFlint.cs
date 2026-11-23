using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// RPU's acmorlis.int (rpu.dat) watches its flint at the head of critter_p_proc, before the caught branch:
/// <code>
/// if (not obj_is_carrying_obj_pid(self_obj, 278) and local_var(9) == 0) set_local_var(9, 1);
/// else if (obj_is_carrying_obj_pid(self_obj, 278) and local_var(9) == 1) set_local_var(9, 0);
/// </code>
/// talk_p_proc and Node004 / Node005 / Node006 read LVAR 9 (the flint is gone); the bytecode of those runs as is.
/// Vanilla's acmorlis has no such watch.
/// </summary>
public static class MorlisFlintProfile
{
    public const string Program = "scripts/acmorlis.int";
    public const int FlintPid = 278, WatchVariable = 9;
    private const int Any = ArroyoHostilityProfile.Any;
    private static readonly (ushort, int?)[] Watch =
    {
        (0x802B, null), (0xC001, Any), (0x80BC, null), (0xC001, FlintPid), (0x80BA, null), (0x8045, null), (0xC001, WatchVariable), (0x80C1, null),
        (0xC001, 0), (0x8033, null), (0x803E, null), (0x802F, null), (0xC001, WatchVariable), (0xC001, 1), (0x80C2, null), (0xC001, Any), (0x8004, null),
        (0xC001, Any), (0x80BC, null), (0xC001, FlintPid), (0x80BA, null), (0xC001, WatchVariable), (0x80C1, null), (0xC001, 1), (0x8033, null),
        (0x803E, null), (0x802F, null), (0xC001, WatchVariable), (0xC001, 0), (0x80C2, null),
    };

    /// <summary>True for RPU's acmorlis with the watch at the head of critter_p_proc (both jumps land past it).</summary>
    public static bool Verify(IntProgram program)
    {
        if (program.Source.Path != Program || ScriptDialogueProfile.RpuPrograms.GetValueOrDefault(Program).Sha256 != program.Source.Sha256) return false;
        int body = program.Procedures.FirstOrDefault(p => p.Name == "critter_p_proc")?.BodyOffset ?? -1;
        if (body < 0 || ArroyoHostilityProfile.Match(program, body, Watch) is not { } found) return false;
        int end = found[^1].Offset + found[^1].Length;
        if (found[1].OperandBits != found[17].Offset || found[15].OperandBits != end || found[17].OperandBits != end)
            throw new InvalidDataException("RPU acmorlis flint watch jumps changed.");
        return true;
    }
}

public sealed partial class WorldSession
{
    private bool? _morlisWatch;
    private bool _morlisTargetResolved;
    private (int Sid, string Key)? _morlisTarget;

    /// <summary>
    /// The RPU Morlis's flint watch (<see cref="MorlisFlintProfile"/>) for her current inventory. CE runs critter_p_proc
    /// over and over outside combat; here it runs as time passes in the village and before any of her procedures starts.
    /// </summary>
    private void UpdateMorlisFlintWatch()
    {
        if (CurrentMap != 4 || InCombat || _talk != null) return;
        if (!_morlisTargetResolved)
        {
            _morlisTargetResolved = true;
            if (ScriptProfile() is { } profile)
            {
                var binding = Current.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == MorlisFlintProfile.Program);
                if (binding != null && profile.SkillProgram(MorlisFlintProfile.Program) is { } program && program.Source.Sha256 == binding.Program.Sha256)
                {
                    _morlisWatch ??= MorlisFlintProfile.Verify(program);
                    if (_morlisWatch == true && Current.Map.AllObjects.FirstOrDefault(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1) is { } morlis)
                        _morlisTarget = (binding.Sid, morlis.Key);
                }
            }
        }
        if (_morlisTarget is not { } target || IsDefeated(4, target.Key)) return;
        if (LocalBlock(4, target.Sid) is not { Length: > MorlisFlintProfile.WatchVariable } existingLocals) return;
        bool carrying = Current.Items.OwnerRemaining(target.Key, MorlisFlintProfile.FlintPid) + _npcReceived.GetValueOrDefault((4, target.Key, MorlisFlintProfile.FlintPid))
            + PlantedQuantity(4, target.Key, MorlisFlintProfile.FlintPid) > 0;
        int watch = existingLocals[MorlisFlintProfile.WatchVariable];
        int nextWatch = (!carrying && watch == 0) ? 1 : (carrying && watch == 1) ? 0 : watch;
        if (nextWatch == watch) return;
        int[] updated = existingLocals.ToArray();
        updated[MorlisFlintProfile.WatchVariable] = nextWatch;
        _scriptLocals[(4, target.Sid)] = updated;
    }
}
