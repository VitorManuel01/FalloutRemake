using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// One spear trap: a spatial script of the map (CE SCRIPT_TYPE_SPATIAL, its built tile and radius) running the audited
/// trap program, with the constants that program holds for it: its own map variable and the wall hole the spear flies from.
/// </summary>
public sealed record TempleTrap(int Sid, int ScriptIndex, string Program, int Tile, int Elevation, int Radius, int MapVariable, int SpearOrigin,
    TrapRules Rules = TrapRules.Vanilla);

/// <summary>
/// Which audited program a trap runs. Rpu (the Restoration Project's rewrite of all 18): the notice goes through the
/// script's roll_vs_stat, a d100 then the same do_check, critical on d100 + (LK - 5) above 95 ("It looks to be part of a
/// trap.", message 100/101); and on the trap tile the dude with Light Step (perk 96) keeps the spear in the wall on a
/// random(0, 1) of 1, the trap still spent. The rest is the Vanilla program's.
/// </summary>
public enum TrapRules { Vanilla, Rpu }

/// <summary>
/// The spear traps of the Temple (ATSrTrp0-E, SprTrp50-53; arcaves.map elevation 1). Every program is checked against the
/// audited ATSrTrp0 bytecode procedure by procedure, with jump targets as instruction indices and debug strings left out,
/// so a copy that only moves code or drops a debug line still matches; only the sid, map variable and spear origin slots
/// may differ, and each must hold one value. What the program does (CE opcodes):
/// - spatial_p_proc, for a critter within the radius: unless found (L0) or fired (L1), do_check(PE, min(0, PE - 2 x
///   distance)) succeeds -> "You see a raised plate." (sprtrp0.msg 102), and when the dude does not run it is found, its
///   walk stops and an armed plate (PID 0x020005B7) appears; on the trap tile, unless fired or its map variable is set, the
///   spear flies (Check_Hit), then L1 = 1 and the map variable = 1;
/// - Check_Hit: do_check(AG, 0) dodges ("You trigger the trap and narrowly avoid...", 104), else critter_dmg(random(1, 4),
///   normal | bypass armor | no animation); the spear lands (PID 320) on the critter or 3 hexes past it;
/// - use_skill_on_p_proc on the armed plate with Traps, unless the map variable is set: roll_vs_skill(Traps, 0) success
///   disarms (generic.msg 102, map variable = 1, a disarmed plate 0x020005B8) and gives 25 XP once; a critical failure
///   sets it off (104: the plate springs, 0x020005B9, and the spear flies at the dude); a failure says 103.
/// </summary>
public sealed class TempleTrapProfile
{
    public const int ArmedPlatePid = 0x020005B7, DisarmedPlatePid = 0x020005B8, SprungPlatePid = 0x020005B9, SpearPid = 320;
    public const int DisarmExperience = 25, MinDamage = 1, MaxDamage = 4, PastHexes = 3;
    public const int SpatialType = 1;

    // The audited ATSrTrp0 shape of each procedure (SHA-256 of its normalized tokens) and where its variable slots sit.
    static readonly (string Procedure, string Shape, int[] Sid, int[] MapVariable, int[] Origin)[] Vanilla =
    {
        ("spatial_p_proc", "d505b4ea7548b0d56c111d530145230c804f460924cf6fa282002ab9126af722", new[] { 86 }, new[] { 168, 228 }, new[] { 176 }),
        ("use_skill_on_p_proc", "cd7cd50da5f7019cf584636d48bdbf4a7c80fca9e3f291116fddadec2ff0a845", new[] { 40, 112, 140, 215 }, new[] { 8, 47, 85, 144, 185 }, Array.Empty<int>()),
        ("timed_event_p_proc", "ae274ca05b54ac372038258d9be20343dbd950558be948d4bc8e206c2e315f63", Array.Empty<int>(), Array.Empty<int>(), new[] { 22 }),
        ("Missile_Fired", "f555668659cf17d925ddfc860ddbaec1754d9042f3748bb3c0900088056b92e7", Array.Empty<int>(), new[] { 3 }, Array.Empty<int>()),
        ("Check_Hit", "30e7ca8c115420e2069b10bfb574236bb8d2177995e32a5e73f0265ec864e870", Array.Empty<int>(), Array.Empty<int>(), new[] { 33 }),
    };
    // The RPU's ATSrTrp0 (rpu.dat, 3966 bytes, the same in all 18): plates it creates after the first carry no script, so
    // only spatial_p_proc holds the sid.
    static readonly (string Procedure, string Shape, int[] Sid, int[] MapVariable, int[] Origin)[] Rpu =
    {
        ("spatial_p_proc", "e1e0547f420794519423d10d2498a866c0613f23591c4a54b67e9f48cb999973", new[] { 90 }, new[] { 172, 279 }, new[] { 187 }),
        ("use_skill_on_p_proc", "b2fa1566ebef7ac8efa730ecaf7dc55cb1aa947e289cf16a531c472199a5b9cb", Array.Empty<int>(), new[] { 8, 47, 96, 140, 192 }, Array.Empty<int>()),
        ("timed_event_p_proc", "6ee086b46d2217a5c7cfff9af5e22b47fbb8f8520feb88f5ec79b1571c0798cf", Array.Empty<int>(), Array.Empty<int>(), new[] { 21 }),
        ("Missile_Fired", "9887d26390252f8820c0427d6538cad7d439d2519bfae02baa709cc09c288dc5", Array.Empty<int>(), new[] { 3 }, Array.Empty<int>()),
        ("Check_Hit", "74766df2cbd776a45b9b43b6ceb9f16bd5f4804efb3df4aadd9e59ee9a0dcdf0", Array.Empty<int>(), Array.Empty<int>(), new[] { 33 }),
        ("roll_vs_stat", "3349dd8549eb83bc94d98abb09f12ab9870620f5bbd2684781318845c5612dbc", Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>()),
    };
    const ushort PushInt = 0xC001, PushString = 0x9001, PushFloat = 0xA001, DebugMessage = 0x8154;

    public IReadOnlyList<TempleTrap> Traps { get; }
    private TempleTrapProfile(TempleTrap[] traps) => Traps = Array.AsReadOnly(traps);
    /// <summary>No traps: a map whose trap programs could not be audited keeps none rather than guessing.</summary>
    public static TempleTrapProfile None { get; } = new(Array.Empty<TempleTrap>());
    /// <summary>A profile of given traps, for synthetic checks.</summary>
    internal static TempleTrapProfile For(params TempleTrap[] traps) => new(traps);

    /// <summary>The traps of a map's spatial scripts that run the trap program; a map without them has none.</summary>
    public static TempleTrapProfile Create(MapDocument map, Func<string, GameResource> read)
    {
        ArgumentNullException.ThrowIfNull(map); ArgumentNullException.ThrowIfNull(read);
        GameResource list = read("scripts/scripts.lst");
        var traps = new List<TempleTrap>();
        foreach (MapScript script in map.ScriptGroups.Where(g => g.Type == SpatialType).SelectMany(g => g.Blocks.SelectMany(b => b.Slots.Take(b.Used))))
        {
            if (script.TypeWords.Length < 2 || script.ScriptIndex < 0) continue;
            ScriptListEntry entry = ScriptListMetadata.Read(list, script.ScriptIndex);
            string name = Path.GetFileNameWithoutExtension(entry.ProgramPath).ToLowerInvariant();
            if (!name.StartsWith("atsrtrp", StringComparison.Ordinal) && !name.StartsWith("sprtrp5", StringComparison.Ordinal)) continue;
            var (sid, variable, origin, rules) = Audit(IntProgram.Read(read(entry.ProgramPath)))
                ?? throw new InvalidDataException($"Trap program {entry.ProgramPath} does not match the audited spear trap.");
            int built = script.TypeWords[0], tile = built & 0x3FFFFFF, elevation = (built >> 29) & 7, radius = script.TypeWords[1];
            // create_object_sid takes the scripts.lst index + 1 (CE subtracts it back).
            if (sid != script.ScriptIndex + 1 || variable < 0 || variable >= map.Prefix.GlobalVariables.Length || !FalloutRemake.Geometry.HexNavigation.Valid(tile)
                || !FalloutRemake.Geometry.HexNavigation.Valid(origin) || elevation > 2 || radius < 0)
                throw new InvalidDataException($"Trap {entry.ProgramPath} holds an impossible sid, map variable, tile or origin.");
            traps.Add(new TempleTrap(script.Sid, script.ScriptIndex, entry.ProgramPath, tile, elevation, radius, variable, origin, rules));
        }
        if (traps.Select(t => t.MapVariable).Distinct().Count() != traps.Count) throw new InvalidDataException("Two traps share a map variable.");
        return new TempleTrapProfile(traps.ToArray());
    }

    /// <summary>
    /// The sid, map variable, spear origin and rules a trap program holds, or null when it is neither audited program.
    /// </summary>
    public static (int Sid, int MapVariable, int Origin, TrapRules Rules)? Audit(IntProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (Match(program, Vanilla) is var (sid, variable, origin)) return (sid, variable, origin, TrapRules.Vanilla);
        if (Match(program, Rpu) is var (rpuSid, rpuVariable, rpuOrigin)) return (rpuSid, rpuVariable, rpuOrigin, TrapRules.Rpu);
        return null;
    }

    static (int Sid, int MapVariable, int Origin)? Match(IntProgram program, (string Procedure, string Shape, int[] Sid, int[] MapVariable, int[] Origin)[] template)
    {
        var sids = new HashSet<int>(); var variables = new HashSet<int>(); var origins = new HashSet<int>();
        foreach (var (name, shape, sidSlots, variableSlots, originSlots) in template)
        {
            int index = program.Procedures.ToList().FindIndex(p => p.Name == name);
            if (index < 0) return null;
            var tokens = Normalize(program.ProcedureInstructions(index).ToArray());
            int Slot(int at) => at < tokens.Count && tokens[at].StartsWith('i') && int.TryParse(tokens[at][1..], out int v) ? v : int.MinValue;
            foreach (int at in sidSlots) sids.Add(Slot(at));
            foreach (int at in variableSlots) variables.Add(Slot(at));
            foreach (int at in originSlots) origins.Add(Slot(at));
            var masked = tokens.Select((t, at) => sidSlots.Contains(at) ? "SID" : variableSlots.Contains(at) ? "MVAR" : originSlots.Contains(at) ? "ORIGIN" : t);
            if (Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(' ', masked)))).ToLowerInvariant() != shape) return null;
        }
        return sids.Count == 1 && variables.Count == 1 && origins.Count == 1 && !sids.Contains(int.MinValue) && !variables.Contains(int.MinValue) && !origins.Contains(int.MinValue)
            ? (sids.Single(), variables.Single(), origins.Single()) : null;
    }

    // A procedure's instructions as tokens: opcodes in hex, integers as i<value>, an integer naming an instruction of the
    // procedure as @<its index> (debug lines removed), strings as S; a pushed string fed straight to debug_msg is dropped.
    static List<string> Normalize(IntInstruction[] instructions)
    {
        var kept = new List<IntInstruction>();
        for (int i = 0; i < instructions.Length; i++)
        {
            if (instructions[i].Opcode == PushString && i + 1 < instructions.Length && instructions[i + 1].Opcode == DebugMessage) { i++; continue; }
            kept.Add(instructions[i]);
        }
        if (instructions.Length == 0) return new List<string>();
        int body = instructions[0].Offset, end = instructions[^1].Offset + instructions[^1].Length;
        var starts = instructions.Select(i => i.Offset).ToHashSet();
        int Target(int offset) => kept.FindIndex(k => k.Offset >= offset) is int at and >= 0 ? at : kept.Count;
        return kept.Select(i => i.Opcode switch
        {
            PushInt when i.OperandBits is int v && v >= body && v < end && starts.Contains(v) => $"@{Target(v)}",
            PushInt => $"i{i.OperandBits}",
            PushString => "S",
            PushFloat => $"f{i.OperandBits}",
            _ => i.Opcode.ToString("X4")
        }).ToList();
    }
}
