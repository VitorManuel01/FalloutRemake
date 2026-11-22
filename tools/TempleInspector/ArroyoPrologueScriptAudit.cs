using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// PRL-01 static audit of the prologue maps (arcaves, artemple, arvillag, argarden, arbridge): exit grids, scripted
/// objects, and for every bound INT its procedures, GVAR/MVAR/LVAR traffic, literal arguments of the opcodes that
/// matter to quests (XP, skills, items, exits) and the dialogue lines resolved from its MSG. Read-only: nothing is
/// executed, so reachability and branch order remain inference.
/// </summary>
public static class ArroyoPrologueScriptAudit
{
    public static readonly int[] PrologueMaps = { 3, 126, 4, 35, 5 };

    // Opcode names and arities follow fallout2-ce interpreter_extra registration (inference, not executed here).
    private static readonly Dictionary<ushort, (string Name, int Arity)> Tracked = new()
    {
        [0x80A1] = ("give_exp_points", 1), [0x80A7] = ("tile_contains_pid_obj", 3), [0x80AA] = ("has_skill", 2),
        [0x80AB] = ("using_skill", 2), [0x80AC] = ("roll_vs_skill", 3), [0x80AD] = ("skill_contest", 3),
        [0x80AE] = ("do_check", 3), [0x80B2] = ("mark_area_known", 3), [0x80B7] = ("create_object_sid", 4),
        [0x80B8] = ("display_msg", 1), [0x80BA] = ("obj_is_carrying_obj_pid", 2), [0x80C2] = ("set_local_var", 2),
        [0x80C4] = ("set_map_var", 2), [0x80C6] = ("set_global_var", 2), [0x80D8] = ("add_obj_to_inven", 2),
        [0x80D9] = ("rm_obj_from_inven", 2), [0x80E1] = ("metarule3", 4), [0x80E4] = ("load_map", 2),
        [0x80E6] = ("set_exit_grids", 5), [0x80ED] = ("kill_critter", 2), [0x80F0] = ("add_timer_event", 3),
        [0x80F4] = ("destroy_object", 1), [0x80FC] = ("game_time_advance", 1), [0x8102] = ("critter_add_trait", 4),
        [0x8105] = ("message_str", 2), [0x810A] = ("float_msg", 3), [0x810B] = ("metarule", 2),
        [0x810D] = ("obj_carrying_pid_obj", 2), [0x8116] = ("add_mult_objs_to_inven", 3),
        [0x8117] = ("rm_mult_objs_from_inven", 3), [0x811E] = ("gsay_reply", 2), [0x811F] = ("gsay_option", 4),
        [0x8120] = ("gsay_message", 3), [0x8121] = ("giq_option", 5), [0x8124] = ("party_add", 1),
        [0x8125] = ("party_remove", 1), [0x8129] = ("gdialog_barter", 1), [0x8139] = ("item_caps_adjust", 2),
        [0x813C] = ("critter_mod_skill", 3),
    };

    /// <summary>The fallout2-ce name of a tracked opcode, or null.</summary>
    internal static string? OpcodeName(ushort opcode) => Tracked.TryGetValue(opcode, out var op) ? op.Name : null;

    public static object Create(GameData data)
    {
        var (language, maps, scripts) = Audit(data, PrologueMaps);
        return new { Status = "PROLOGUE_SCRIPT_AUDIT_OK", Language = language, Maps = maps, Scripts = scripts };
    }

    /// <summary>The per-map audit (exits, scripted objects, map script) and every bound INT, for any set of maps.</summary>
    internal static (string Language, List<object> Maps, Dictionary<string, object> Scripts) Audit(GameData data, IEnumerable<int> mapIds)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var text = new PrototypeTextCatalog(data.Read, data.FindPaths("pro_"));
        var globals = GameGlobalFile.Read(data.Read("data/vault13.gam"));
        string language = text.Language;
        var scripts = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var maps = new List<object>();
        foreach (int id in mapIds)
        {
            MapDocument map = catalog.Load(data, id);
            MapLayoutWriter.Verify(map);
            var protos = map.Prototypes.ToDictionary(p => p.Pid);
            string Name(int pid) => protos.TryGetValue(pid, out var p) ? text.Resolve(p)?.Name ?? $"0x{pid:X8}" : $"0x{pid:X8}";
            var bindings = map.ScriptBindings.ToDictionary(b => b.Sid);
            var exits = map.ObjectLayers.SelectMany(l => l.Objects)
                .Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017)
                .Select(o => new
                {
                    o.Header.Elevation, o.Header.Tile, Hidden = (o.Header.Flags & 0x1) != 0,
                    DestinationMap = o.State.GetValueOrDefault("destinationMap", int.MinValue),
                    DestinationElevation = o.State.GetValueOrDefault("destinationElevation", int.MinValue),
                    DestinationTile = o.State.GetValueOrDefault("destinationTile", int.MinValue),
                    DestinationRotation = o.State.GetValueOrDefault("destinationRotation", int.MinValue),
                }).ToArray();
            var exitGroups = exits.GroupBy(e => (e.Elevation, e.DestinationMap, e.DestinationElevation, e.DestinationTile, e.DestinationRotation))
                .Select(g => new { g.Key.Elevation, g.Key.DestinationMap, g.Key.DestinationElevation, g.Key.DestinationTile,
                    g.Key.DestinationRotation, Hexes = g.Count(), Hidden = g.Count(e => e.Hidden), SampleTile = g.Min(e => e.Tile) })
                .OrderBy(g => g.Elevation).ThenBy(g => g.DestinationMap).ToArray();
            var scripted = map.AllObjects.Where(o => o.Header.Sid != -1 && bindings.ContainsKey(o.Header.Sid))
                .Select(o => new { o.Header.Pid, Name = Name(o.Header.Pid), o.Header.Tile, o.Header.Elevation, o.Header.Sid,
                    Script = bindings[o.Header.Sid].Program.Path,
                    Inventory = o.Inventory.Select(i => new { i.Object.Header.Pid, Name = Name(i.Object.Header.Pid), i.Quantity }).ToArray() })
                .OrderBy(o => o.Script).ThenBy(o => o.Tile).ToArray();
            string? mapScript = null;
            if (map.Prefix.Header.ScriptIndex > 0)
            {
                var entry = ScriptListMetadata.Read(data.Read("scripts/scripts.lst"), map.Prefix.Header.ScriptIndex - 1);
                mapScript = entry.ProgramPath;
            }
            foreach (string path in scripted.Select(s => s.Script).Append(mapScript).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                if (!scripts.ContainsKey(path)) scripts[path] = Script(data, path, language, globals);
            maps.Add(new
            {
                MapId = id, map.Source.Path, map.Source.Sha256,
                Entering = new { map.Prefix.Header.EnteringElevation, map.Prefix.Header.EnteringTile, map.Prefix.Header.EnteringRotation },
                MapScript = mapScript, MapVariables = map.Prefix.GlobalVariables.Length, Exits = exitGroups,
                ScriptedObjects = scripted,
            });
        }
        return (language, maps, scripts);
    }

    private static object Script(GameData data, string path, string language, GameGlobalFile globals)
    {
        IntProgram program = IntProgram.Read(data.Read(path));
        string stem = Path.GetFileNameWithoutExtension(path);
        Dictionary<int, string> lines = new();
        string msgPath = $"text/{language}/dialog/{stem}.msg";
        try { foreach (var e in MessageTextFile.Read(data.Read(msgPath)).Entries) lines[e.Key] = e.Value.Text; }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException or FileNotFoundException) { msgPath = "(missing)"; }
        string? Line(int? id) => id is int n && lines.TryGetValue(n, out var s) ? (s.Length > 140 ? s[..140] + "…" : s) : null;
        var bodies = program.Procedures.Where(p => (p.Flags & 4) == 0).ToArray();
        string Owner(int offset) => bodies.Where(p => p.BodyOffset <= offset).OrderByDescending(p => p.BodyOffset).FirstOrDefault()?.Name ?? "?";
        string? GlobalName(int index) => globals.Entries.FirstOrDefault(g => g.Index == index)?.Name;
        var code = program.Instructions;
        var calls = new List<object>();
        for (int i = 0; i < code.Count; i++)
        {
            if (!Tracked.TryGetValue(code[i].Opcode, out var op)) continue;
            int?[] args = new int?[op.Arity];
            for (int a = 0; a < op.Arity; a++)
            {
                int at = i - op.Arity + a;
                args[a] = at >= 0 && code[at] is { Opcode: 0xC001, OperandBits: int v } ? v : null;
            }
            int? msg = op.Name switch
            {
                "gsay_reply" or "message_str" => args[1], "gsay_message" => args[1], "giq_option" => args[2],
                "gsay_option" => args[1], "float_msg" => args[1], _ => null,
            };
            calls.Add(new { code[i].Offset, Procedure = Owner(code[i].Offset), Op = op.Name, Args = args,
                Global = op.Name == "set_global_var" && args[0] is int g ? GlobalName(g) : null, Text = Line(msg) });
        }
        var reads = IntVariableReads.Inspect(program);
        var writes = IntVariableWrites.Inspect(program);
        object Vars(IntVariableScope scope) => new
        {
            Read = reads.Where(r => r.Scope == scope).Select(r => r.Index).Distinct().OrderBy(x => x).ToArray(),
            Written = writes.Where(w => w.Scope == scope).GroupBy(w => w.Index).OrderBy(g => g.Key)
                .Select(g => new { Index = g.Key, Name = scope == IntVariableScope.GameGlobal ? GlobalName(g.Key) : null,
                    Values = g.Select(w => w.Value).Distinct().OrderBy(v => v).ToArray() }).ToArray(),
        };
        int locals = -1;
        try
        {
            var list = data.Read("scripts/scripts.lst");
            for (int index = 0; index < 2000; index++)
            {
                ScriptListEntry entry;
                try { entry = ScriptListMetadata.Read(list, index); } catch (InvalidDataException) { break; }
                if (string.Equals(entry.ProgramPath, path, StringComparison.OrdinalIgnoreCase)) { locals = entry.DeclaredLocals; break; }
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException) { }
        return new
        {
            program.Source.Size, program.Source.Sha256, DeclaredLocals = locals, Message = msgPath, MessageLines = lines.Count,
            Procedures = program.Procedures.Where(p => (p.Flags & 4) == 0).Select(p => p.Name).ToArray(),
            Globals = Vars(IntVariableScope.GameGlobal), MapVariables = Vars(IntVariableScope.Map), Locals = Vars(IntVariableScope.ScriptLocal),
            External = IntExternalReferences.Inspect(program).Select(r => $"{r.Operation}:{r.Identifier}").Distinct().ToArray(),
            Calls = calls,
        };
    }
}
