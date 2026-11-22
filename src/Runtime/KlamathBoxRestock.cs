using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>One check_restock_item block: target = random(Min, Max); below it the box tops up with Chance% odds, above it drops the surplus.</summary>
public sealed record BoxRestockItem(int Pid, int Min, int Max, int Chance);

/// <summary>A merchant box's restock (its map_enter_p_proc), read from a pinned RPU copy.</summary>
public sealed record BoxRestockScript(string Program, IReadOnlyList<BoxRestockItem> Items, int PeriodTicks, IReadOnlySet<int> QuestPids);

/// <summary>
/// KLA-001 slice 4b: the Klamath merchant boxes (kibbox, kisbox, kidbox). Their map_enter_p_proc (verified on the RPU bytecode,
/// mods/rpu.dat) does, in order:
/// <list type="number">
/// <item>sets the exported box variable to self_obj; on the first entry (LVAR 3 == 0) LVAR 3 = 1, LVAR 0 = 0, LVAR 1 = 1;</item>
/// <item>when LVAR 7 &lt; game_time: move_quest_items() moves the 53 listed quest PIDs to a temporary box (unless an sfall ini
/// setting is off or it is the map's first run), then one block per stock item (below), then restore_critical_items() puts the
/// quest items back, and LVAR 7 = game_time + 18144000 (21 days);</item>
/// <item>locks the box when LVAR 0 == 0, unlocks it otherwise.</item>
/// </list>
/// Each block (the same 352-instruction shape, jump targets relative): g0 = random(min, max); if the box holds fewer than g0
/// of the PID, with chance >= random(1, 100) it creates the PID and add_mult_objs_to_inven(self, it, g0 - held); if it holds more,
/// it removes held - g0 (rm_mult_objs_from_inven, destroy_object). Only the PID, min, max and chance differ between blocks.
/// </summary>
public static class KlamathBoxRestock
{
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuPrograms = new Dictionary<string, (int, string)>
    {
        ["scripts/kibbox.int"] = (35322, "0E1EE3778A3849643D101C228C5B7B21CE4932EF1BF1D322F7A4466CF298403C"),
        ["scripts/kisbox.int"] = (31494, "FDE37A393AF919C774507AC767FB0AEAD80C061868EACA5DAC3865D3A786D75D"),
        ["scripts/kidbox.int"] = (21286, "0EA0F44A47872F102B14D0A27D5E2AE22D8E36BE840851177DC9EDC69DEF95CC"),
    };
    public const int NextRestockLocal = 7, FirstEntryLocal = 3, LockLocal = 0;
    // Positions inside a block (from its first instruction): min, max, the PID's first use, the chance.
    private const int MinAt = 0, MaxAt = 1, PidAt = 7, ChanceAt = 14, BlockLength = 352;

    public static BoxRestockScript? Match(IntProgram program)
    {
        if (!RpuPrograms.TryGetValue(program.Source.Path, out var known) || known.Size != program.Source.Size || known.Sha256 != program.Source.Sha256)
            return null;
        IntProcedure? enter = program.Procedures.FirstOrDefault(p => p.Name == "map_enter_p_proc");
        IntProcedure? quest = program.Procedures.FirstOrDefault(p => p.Name == "move_quest_items");
        if (enter == null || quest == null) return null;
        IntInstruction[] code = program.ProcedureInstructions(enter.Index).ToArray();
        // A block starts two instructions before "random; 0; store_global": its min and max.
        var starts = Enumerable.Range(2, Math.Max(0, code.Length - 4))
            .Where(k => code[k].Opcode == 0x80B4 && code[k + 1] is { Opcode: 0xC001, OperandBits: 0 } && code[k + 2].Opcode == 0x8013)
            .Select(k => k - 2).ToArray();
        if (starts.Length == 0 || starts.Zip(starts.Skip(1), (a, b) => b - a).Any(gap => gap != BlockLength)) return null;
        string Token(IntInstruction ins) => ins.Opcode == 0xC001 && ins.OperandBits is int v && v >= program.CodeOffset
            ? $"J{v - ins.Offset}" : ins.Opcode == 0xC001 ? $"#{ins.OperandBits}" : $"{ins.Opcode:X4}";
        int[] pidSlots = Enumerable.Range(0, BlockLength).Where(k => code[starts[0] + k] is { Opcode: 0xC001 } c && c.OperandBits == code[starts[0] + PidAt].OperandBits).ToArray();
        var items = new List<BoxRestockItem>();
        foreach (int s in starts)
        {
            if (s + BlockLength > code.Length) return null;
            int pid = code[s + PidAt].OperandBits ?? -1;
            for (int k = 0; k < BlockLength; k++)
            {
                if (k is MinAt or MaxAt or ChanceAt) { if (code[s + k].Opcode != 0xC001) return null; continue; }
                if (pidSlots.Contains(k)) { if (code[s + k].Opcode != 0xC001 || code[s + k].OperandBits != pid) return null; continue; }
                if (Token(code[s + k]) != Token(code[starts[0] + k])) return null;
            }
            int min = code[s + MinAt].OperandBits!.Value, max = code[s + MaxAt].OperandBits!.Value, chance = code[s + ChanceAt].OperandBits!.Value;
            if (pid <= 0 || min < 0 || max < min || chance is < 0 or > 100) return null;
            items.Add(new(pid, min, max, chance));
        }
        // The tail: LVAR 7 = game_time + period.
        int tail = starts[^1] + BlockLength;
        int period = -1;
        for (int k = tail; k + 4 < code.Length; k++)
            if (code[k] is { Opcode: 0xC001, OperandBits: NextRestockLocal } && code[k + 1].Opcode == 0xC001 && code[k + 2].Opcode == 0x80EA
                && code[k + 3].Opcode == 0x8039 && code[k + 4].Opcode == 0x80C2) { period = code[k + 1].OperandBits!.Value; break; }
        if (period <= 0) return null;
        var questCode = program.ProcedureInstructions(quest.Index).ToArray();
        var questPids = Enumerable.Range(1, questCode.Length - 1).Where(k => questCode[k].Opcode == 0x8257 && questCode[k - 1].Opcode == 0xC001)
            .Select(k => questCode[k - 1].OperandBits!.Value).ToHashSet();
        return new(program.Source.Path, items, period, questPids);
    }

    /// <summary>
    /// One restock pass over the box's holdings (PID → units): the change per PID, in block order. Quest PIDs the box holds
    /// sit out of the pass (move_quest_items / restore_critical_items), so a block never counts or removes them.
    /// </summary>
    public static IReadOnlyList<(int Pid, int Change)> Pass(BoxRestockScript script, IReadOnlyDictionary<int, int> held, Func<int, int, int> random)
    {
        var count = new Dictionary<int, int>(held);
        var changes = new List<(int, int)>();
        foreach (var item in script.Items)
        {
            int target = random(item.Min, item.Max);
            int have = script.QuestPids.Contains(item.Pid) ? 0 : count.GetValueOrDefault(item.Pid);
            if (have < target)
            {
                if (item.Chance >= random(1, 100)) { changes.Add((item.Pid, target - have)); count[item.Pid] = count.GetValueOrDefault(item.Pid) + target - have; }
            }
            else if (have > target) { changes.Add((item.Pid, target - have)); count[item.Pid] -= have - target; }
        }
        return changes;
    }
}
