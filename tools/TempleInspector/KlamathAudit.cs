using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FalloutRemake.Import;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// KLA-001 static audit of Klamath (area 2 of city.txt and every map named kla* in maps.txt). Reuses the prologue
/// audit per map (exits, scripted objects, bound INTs with their variable traffic and dialogue lines) and adds what the
/// next slices need: the town entrances, the exit graph inside and outside Klamath, the critter roster, the scripts
/// that touch the party (Sulik/Vic) or barter, and the opcodes Klamath uses that no prologue script does (the gap of
/// the bounded INT interpreter). Read-only: nothing is executed, so reachability and branch order remain inference.
/// </summary>
public static class KlamathAudit
{
    public const int KlamathArea = 2;

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        int[] ids = catalog.Entries.Where(e => Path.GetFileName(e.ResourcePath).StartsWith("kla", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Id).ToArray();
        if (ids.Length == 0) throw new InvalidDataException("maps.txt has no Klamath (kla*) map.");
        // The catalog refuses a MAP whose header index differs from maps.txt (Vanilla klaratcv/klagraz carry -1; RPU fixed
        // them). Those maps are reported, not audited.
        var refused = new List<object>();
        var refusedIds = new HashSet<int>();
        foreach (int id in ids)
        {
            try { catalog.Load(data, id); }
            catch (InvalidDataException error)
            {
                var entry = catalog.Get(id);
                refusedIds.Add(id);
                refused.Add(new { MapId = id, entry.ResourcePath, HeaderIndex = MapDocument.Read(data.Read(entry.ResourcePath), data.Read).Prefix.Header.MapIndex,
                    Reason = error.Message });
            }
        }
        int[] all = ids;
        ids = ids.Where(id => !refusedIds.Contains(id)).ToArray();
        var entrances = Entrances(Encoding.Latin1.GetString(data.Read("data/city.txt").Bytes), KlamathArea)
            .Select(e => new { e.Index, e.On, e.X, e.Y, e.LookupName, MapId = catalog.Entries.FirstOrDefault(m =>
                string.Equals(m.Name, e.LookupName, StringComparison.OrdinalIgnoreCase))?.Id, e.Elevation, e.Tile, e.Rotation }).ToArray();
        var (language, maps, scripts) = ArroyoPrologueScriptAudit.Audit(data, ids);
        var (_, _, prologue) = ArroyoPrologueScriptAudit.Audit(data, ArroyoPrologueScriptAudit.PrologueMaps);

        var text = new PrototypeTextCatalog(data.Read, data.FindPaths("pro_"));
        var rosters = new List<object>();
        var graph = new List<object>();
        var ladders = new List<object>();
        foreach (int id in ids)
        {
            MapDocument map = catalog.Load(data, id);
            var protos = map.Prototypes.ToDictionary(p => p.Pid);
            string Name(int pid) => protos.TryGetValue(pid, out var p) ? text.Resolve(p)?.Name ?? $"0x{pid:X8}" : $"0x{pid:X8}";
            var bindings = map.ScriptBindings.ToDictionary(b => b.Sid);
            var critters = map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid >> 24 == 1).ToArray();
            rosters.Add(new
            {
                MapId = id, Critters = critters.Length,
                Kinds = critters.GroupBy(c => (c.Header.Pid, Script: c.Header.Sid != -1 && bindings.TryGetValue(c.Header.Sid, out var b) ? b.Program.Path : null))
                    .Select(g => new { g.Key.Pid, Name = Name(g.Key.Pid), g.Key.Script, Count = g.Count(),
                        Elevations = g.Select(c => c.Header.Elevation).Distinct().OrderBy(e => e).ToArray() })
                    .OrderBy(k => k.Script ?? "~").ThenBy(k => k.Pid).ToArray(),
            });
            foreach (var exit in map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017)
                         .GroupBy(o => (o.Header.Elevation, Map: o.State.GetValueOrDefault("destinationMap", int.MinValue))))
                graph.Add(new { From = id, exit.Key.Elevation, To = exit.Key.Map, Hexes = exit.Count(),
                    Kind = exit.Key.Map == -2 ? "worldmap" : all.Contains(exit.Key.Map) ? "klamath" : "outside" });
            // Stairs (scenery subtype 1) and ladders (3 bottom, 4 top) carry their own destination: map -1 is the same map,
            // the built tile packs tile | rotation << 26 | elevation << 29 (CE builtTile layout).
            foreach (var o in map.ObjectLayers.SelectMany(l => l.Objects))
            {
                if (!protos.TryGetValue(o.Header.Pid, out var proto) || proto.Type != 2 || proto.Subtype is not (1 or 3 or 4)) continue;
                int built = o.State.GetValueOrDefault("destinationBuiltTile", -1), dest = o.State.GetValueOrDefault("destinationMap", -1);
                ladders.Add(new { From = id, o.Header.Elevation, o.Header.Tile, Name = Name(o.Header.Pid),
                    Kind = proto.Subtype switch { 1 => "stairs", 3 => "ladder-bottom", _ => "ladder-top" },
                    ToMap = dest, ToElevation = built == -1 ? (int?)null : (built >> 29) & 7, ToTile = built == -1 ? (int?)null : built & 0x3FFFFFF,
                    ToRotation = built == -1 ? (int?)null : (built >> 26) & 7, Script = o.Header.Sid != -1 && bindings.TryGetValue(o.Header.Sid, out var lb) ? lb.Program.Path : null });
            }
        }

        // Scripts by what the next slices need (from the literal-argument scan of the shared audit).
        var party = new List<object>();
        var barter = new List<object>();
        var opcodeUse = new Dictionary<ushort, List<string>>();
        var prologueOpcodes = new HashSet<ushort>(prologue.Keys.SelectMany(p => IntProgram.Read(data.Read(p)).Instructions.Select(i => i.Opcode)));
        foreach (string path in scripts.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            IntProgram program = IntProgram.Read(data.Read(path));
            var ops = program.Instructions.Select(i => i.Opcode).ToHashSet();
            if (ops.Contains(0x8124) || ops.Contains(0x8125)) party.Add(new { Script = path, Add = ops.Contains(0x8124), Remove = ops.Contains(0x8125) });
            if (ops.Contains(0x8129)) barter.Add(path);
            foreach (ushort op in ops.Where(o => !prologueOpcodes.Contains(o)))
                (opcodeUse.TryGetValue(op, out var list) ? list : opcodeUse[op] = new()).Add(Path.GetFileNameWithoutExtension(path));
        }
        var newOpcodes = opcodeUse.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Key)
            .Select(p => new { Opcode = $"0x{p.Key:X4}", Name = ArroyoPrologueScriptAudit.OpcodeName(p.Key), Scripts = p.Value.Count,
                Sample = p.Value.Take(6).ToArray() }).ToArray();

        return new
        {
            Status = "KLAMATH_AUDIT_OK", Language = language, MapIds = ids, Refused = refused, Entrances = entrances,
            ExitGraph = graph, Ladders = ladders, Rosters = rosters,
            Summary = new { Maps = ids.Length, Scripts = scripts.Count, PrologueScripts = prologue.Count,
                PartyScripts = party, BarterScripts = barter, OpcodesBeyondPrologue = newOpcodes },
            Maps = maps, Scripts = scripts,
        };
    }

    internal sealed record CityEntrance(int Index, bool On, int X, int Y, string LookupName, int Elevation, int Tile, int Rotation);

    /// <summary>The entrance_N lines of one [Area NN] section of city.txt (state,x,y,lookup name,elevation,tile,rotation).</summary>
    internal static IReadOnlyList<CityEntrance> Entrances(string city, int area)
    {
        var result = new List<CityEntrance>();
        bool inside = false;
        foreach (string raw in city.Split('\n'))
        {
            string line = raw.Split(';')[0].Trim();
            if (line.StartsWith('[')) { inside = string.Equals(line, $"[Area {area:D2}]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inside || !line.StartsWith("entrance_", StringComparison.OrdinalIgnoreCase) || line.IndexOf('=') is not (> 0 and var eq)) continue;
            string[] f = line[(eq + 1)..].Split(',').Select(s => s.Trim()).ToArray();
            if (f.Length != 7 || !int.TryParse(line["entrance_".Length..eq], out int index))
                throw new InvalidDataException($"Unsupported city.txt entrance line: {line}");
            result.Add(new CityEntrance(index, f[0].Equals("On", StringComparison.OrdinalIgnoreCase), int.Parse(f[1]), int.Parse(f[2]), f[3],
                int.Parse(f[4]), int.Parse(f[5]), int.Parse(f[6])));
        }
        return result;
    }
}
