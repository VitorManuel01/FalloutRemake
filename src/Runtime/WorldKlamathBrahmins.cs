using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>A pile a Klamath brahmin dropped on the current map (optional, inside v14; ziBraPoo destroys it on map exit).</summary>
public sealed record SavedBrahminDung([property: JsonRequired] int Map, [property: JsonRequired] string Key,
    [property: JsonRequired] int Tile, [property: JsonRequired] int Elevation);

/// <summary>
/// Klamath's brahmins, read from their pinned RPU copies (rpu.dat; Vanilla's zcbrahmn and kcbrahmn are other programs and
/// keep the behaviour they had):
/// <list type="bullet">
/// <item><c>zcbrahmn.int</c> (Downtown's three) and <c>kcdunbra.int</c> (the pen's rustled herd, created by kladwtwn with
/// SID 1389). map_enter_p_proc, on an entry that is not a load (metarule 22): a prone brahmin stands up
/// (animate_stand_obj), then it queues only fixed_param 3, 0..1 s later. fixed_param 3, every random(120, 300) s:
/// zcbrahmn with <c>random(1, 3) == 1</c>, kcdunbra always, floats 203:206 (":: GRUNT ::", color 8) and creates PID
/// 0x020002EC ("Goo", MSTR52.FRM, flat and not blocking) with SID 848 (ziBraPoo) one hex behind it
/// (<c>tile_num_in_direction(tile, (rotation + 3) % 6, 1)</c>). fixed_param 1 (stroll) and 2 (moos) are never queued.</item>
/// <item><c>kcbrahmn.int</c> (the Grazing herd): no timer.</item>
/// <item>All three: use_obj_on_p_proc consumes one of Beer 124, Booze 125, Gamma Gulp Beer 310, Roentgen Rum 311,
/// Rot Gut 469 and Bottle of wine 542 and, when it is not already prone, plays 14/20/48 and leaves it lying (the same CE
/// reading as <see cref="ArroyoBrahminDrink"/>; nothing stands it up but a later entry).</item>
/// <item><c>ziBraPoo.int</c>: map_enter_p_proc (not a load) and map_exit_p_proc destroy the pile; use_obj_on_p_proc with
/// the Shovel (289) overrides and destroys it.</item>
/// </list>
/// Not covered: push_p_proc (a party member passing a Strength check knocks it down for 10..30 s), since the remake has no
/// push action. Inferences: a dead brahmin drops nothing, and a load re-queues fixed_param 3 a full random(120, 300) s
/// away (CE keeps the pending event in its saved queue).
/// </summary>
internal static class KlamathBrahmins
{
    internal enum Herd { Generic, Rustled, Grazing }

    internal const string Generic = "scripts/zcbrahmn.int", Rustled = "scripts/kcdunbra.int", Grazing = "scripts/kcbrahmn.int",
        Dung = "scripts/zibrapoo.int";
    internal static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> Programs = new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase)
    {
        [Generic] = (2502, "0DA0050EC4D8DDE4DB42BDD964EA7EA02F58BF265E67015815466122EFACABE2"),
        [Rustled] = (2656, "61F6887B8ABB0810815AC89BB6D10A9C2626766EA1F7C8EF78A717BED669CEB6"),
        [Grazing] = (1558, "1EC9A3A4CC48045548062DDF4BCE9B586A7DDF1E029AC86910CCCC6AE4C773E4"),
        [Dung] = (452, "14E7C41A864B9EFD5D9B5504E1AF9E1887A2D64FB02AFB32AB4C5E5ABE0D22A4"),
    };
    internal static readonly int[] Drinks = { 124, 125, 310, 311, 469, 542 };
    internal const int DungPid = 0x020002EC, ShovelPid = 289;
    internal const int Messages = 203, Grunt = 206, GruntColor = 8;
    internal const int DropMin = 120, DropMax = 300, FirstDropMax = 1;
    internal const string DungPrefix = "dung:";

    internal static Herd? HerdOf(string path) => path.ToLowerInvariant() switch
    {
        Generic => Herd.Generic,
        Rustled => Herd.Rustled,
        Grazing => Herd.Grazing,
        _ => null,
    };
}

public sealed partial class WorldSession
{
    private readonly Dictionary<string, IntProgram?> _klamathBrahminPrograms = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SavedBrahminDung> _brahminDung = new();
    // fixed_param 3 of the current map's brahmins (key → ticks left). Not saved (see KlamathBrahmins).
    private readonly Dictionary<string, int> _dungTimers = new(StringComparer.Ordinal);
    private int _dungTimerMap = -1, _dungSerial;
    private bool _dungEntry;

    /// <summary>The piles on the current map (the presentation draws them; the Shovel removes one).</summary>
    public IReadOnlyList<SavedBrahminDung> BrahminDung => _brahminDung.Where(d => d.Map == CurrentMap).ToArray();

    /// <summary>A pinned RPU program of <see cref="KlamathBrahmins"/>, read once; null when the data holds another copy.</summary>
    private IntProgram? KlamathBrahminProgram(string path)
    {
        if (!KlamathBrahmins.Programs.TryGetValue(path, out var pin) || ScriptProfile()?.ReadProgram is not { } read) return null;
        if (!_klamathBrahminPrograms.TryGetValue(path, out IntProgram? program))
        {
            try { program = read(path); }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { program = null; }
            if (program != null && (program.Source.Size != pin.Size || program.Source.Sha256 != pin.Sha256)) program = null;
            _klamathBrahminPrograms[path] = program;
        }
        return program;
    }

    /// <summary>A Klamath brahmin bound to a pinned program: a MAP critter by its script slot, the pen's herd by kladwtwn's SID.</summary>
    private (KlamathBrahmins.Herd Herd, IntProgram Program)? KlamathBrahmin(int map, MapObject critter)
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(map) || critter.Header.Pid >> 24 != 1 || !_areas.TryGetValue(map, out var area)) return null;
        string? path;
        if (SpawnedCritter(map, critter.Key) is { } spawned) path = RustledBrahmin(spawned) ? KlamathBrahmins.Rustled : null;
        else if (critter.Header.Sid == -1 || area.Map.FindScriptBinding(critter.Header.Sid) is not { } binding
            || !KlamathBrahmins.Programs.TryGetValue(binding.Program.Path, out var pin)
            || binding.Program.Size != pin.Size || binding.Program.Sha256 != pin.Sha256) path = null;
        else path = binding.Program.Path;
        if (path == null || KlamathBrahmins.HerdOf(path) is not { } herd || herd == KlamathBrahmins.Herd.Rustled && SpawnedCritter(map, critter.Key) == null
            || KlamathBrahminProgram(path) is not { } program) return null;
        return (herd, program);
    }

    /// <summary>The living, drawn brahmins of the current map whose fixed_param 3 runs (zcbrahmn and kcdunbra).</summary>
    private IEnumerable<(MapObject Brahmin, KlamathBrahmins.Herd Herd)> DroppingBrahmins()
    {
        if (!PrologueWorldMap.KlamathMaps.Contains(CurrentMap) || KlamathBrahminProgram(KlamathBrahmins.Dung) == null) yield break;
        foreach (MapObject source in Current.Map.AllObjects)
        {
            if (KlamathBrahmin(CurrentMap, source) is not { Herd: not KlamathBrahmins.Herd.Grazing and var herd } || IsDefeated(CurrentMap, source.Key)) continue;
            MapObject brahmin = EffectiveObject(CurrentMap, source);
            if (HexNavigation.Valid(brahmin.Header.Tile) && (brahmin.Header.Flags & HexNavigation.Hidden) == 0) yield return (brahmin, herd);
        }
    }

    /// <summary>The brahmins' fixed_param 3 on game time: queued on the first look at a map, then every 120..300 s.</summary>
    private void AdvanceBrahminDung(int ticks, ICombatRandom random)
    {
        if (_dungTimerMap != CurrentMap)
        {
            _dungTimers.Clear(); _dungTimerMap = CurrentMap;
            bool entry = _dungEntry; _dungEntry = false;
            foreach (var (brahmin, _) in DroppingBrahmins())
                _dungTimers[brahmin.Key] = (entry ? random.Between(0, KlamathBrahmins.FirstDropMax)
                    : random.Between(KlamathBrahmins.DropMin, KlamathBrahmins.DropMax)) * PoisonRules.TicksPerSecond;
        }
        if (InCombat || _talk != null || ticks <= 0 || _dungTimers.Count == 0) return;
        var brahmins = DroppingBrahmins().ToDictionary(b => b.Brahmin.Key, StringComparer.Ordinal);
        foreach (string key in _dungTimers.Keys.ToArray())
        {
            if ((_dungTimers[key] -= ticks) > 0) continue;
            if (!brahmins.TryGetValue(key, out var due)) { _dungTimers.Remove(key); continue; }
            if (due.Herd == KlamathBrahmins.Herd.Rustled || random.Between(1, 3) == 1) DropDung(due.Brahmin);
            _dungTimers[key] = random.Between(KlamathBrahmins.DropMin, KlamathBrahmins.DropMax) * PoisonRules.TicksPerSecond;
        }
    }

    private void DropDung(MapObject brahmin)
    {
        string grunt = ScriptProfile()!.Message(KlamathBrahmins.Messages, KlamathBrahmins.Grunt);
        _scriptFloats.Add(new ScriptFloat(brahmin.Key, grunt, KlamathBrahmins.GruntColor));
        if (_scriptFloats.Count > ScriptFloatLimit) _scriptFloats.RemoveRange(0, _scriptFloats.Count - ScriptFloatLimit);
        _townsfolkLines.Add((brahmin.Key, grunt));
        int tile = OriginalPathfinder.TileInDirection(brahmin.Header.Tile, (brahmin.Header.Rotation + 3) % 6, 1);
        if (HexNavigation.Valid(tile))
            _brahminDung.Add(new(CurrentMap, $"{KlamathBrahmins.DungPrefix}{CurrentMap}:{++_dungSerial}", tile, brahmin.Header.Elevation));
        TempleRevision++;
    }

    /// <summary>A pile of the current map (its ziBraPoo use_obj_on_p_proc takes the Shovel).</summary>
    private SavedBrahminDung? DungAt(string key) => _brahminDung.FirstOrDefault(d => d.Map == CurrentMap && d.Key == key);

    private SceneryItemUse ShovelDung(CarriedItem item, SavedBrahminDung dung)
    {
        // Anything but the Shovel: no override, and the engine's default use of an item on scenery does nothing.
        if (item.Source.Header.Pid != KlamathBrahmins.ShovelPid) return new(SceneryItemUseStatus.Unsupported, Array.Empty<string>());
        _brahminDung.Remove(dung);
        TempleRevision++;
        return new(SceneryItemUseStatus.Ready, Array.Empty<string>());
    }

    /// <summary>A map change: ziBraPoo's map_exit_p_proc and map_enter_p_proc clear both maps' piles; the brahmins requeue.</summary>
    private void EnterKlamathBrahmins(int previousMap)
    {
        if (_brahminDung.RemoveAll(d => d.Map == previousMap || d.Map == CurrentMap) > 0) TempleRevision++;
        _dungEntry = true; _dungTimerMap = -1;
    }

    private SavedBrahminDung[]? CaptureBrahminDung() => _brahminDung.Count == 0 ? null : _brahminDung.ToArray();

    private void RestoreBrahminDung(SavedBrahminDung[]? saved, int currentMap)
    {
        _brahminDung.Clear(); _dungTimers.Clear(); _dungTimerMap = -1; _dungEntry = false; _dungSerial = 0;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (SavedBrahminDung row in saved ?? Array.Empty<SavedBrahminDung>())
        {
            string prefix = $"{KlamathBrahmins.DungPrefix}{currentMap}:";
            if (row?.Key == null || row.Map != currentMap || !PrologueWorldMap.KlamathMaps.Contains(row.Map) || !row.Key.StartsWith(prefix, StringComparison.Ordinal)
                || !int.TryParse(row.Key.AsSpan(prefix.Length), out int serial) || serial <= 0 || !HexNavigation.Valid(row.Tile)
                || row.Elevation is < 0 or > 2 || !keys.Add(row.Key) || KlamathBrahminProgram(KlamathBrahmins.Dung) == null)
                throw new InvalidDataException("Checkpoint brahmin dung is not a pile on the current Klamath map.");
            _brahminDung.Add(row);
            _dungSerial = Math.Max(_dungSerial, serial);
        }
    }

    private void ResetBrahminDung()
    {
        _brahminDung.Clear(); _dungTimers.Clear(); _dungTimerMap = -1; _dungEntry = false; _dungSerial = 0;
    }

    /// <summary>
    /// kctorr critter_p_proc @2500, first branch: <c>if (LVAR 5 == 0 and map_var(18) &gt; 0 and obj visible)</c> runs Node021
    /// (a float, 500..506 by a roll and the dude's sex) and sets LVAR 5 = 2. On the Grazing, kcbrahmn's destroy_p_proc sets
    /// MVAR 18 when the dude kills a brahmin; the next branch then attacks him on sight (<see cref="ScriptHostile"/>).
    /// </summary>
    private void UpdateGrazingTorrAnger()
    {
        if (CurrentMap != KlamathGrazing.Map || InCombat || _talk != null || GrazingVariable(KlamathGrazing.DudeKilledBrahmin) <= 0
            || GrazingTorr() is not { } source || IsDefeated(CurrentMap, source.Key)
            || ScriptProfile()?.Program(KlamathMerchants.TorrProgram) is not { } program
            || KlamathCombatant(CurrentMap, source) is not { Program: var pinned } || !ReferenceEquals(pinned, program)) return;
        MapObject torr = EffectiveObject(CurrentMap, source);
        if ((torr.Header.Flags & HexNavigation.Hidden) != 0 || LocalBlock(CurrentMap, torr.Header.Sid)?.ToArray() is not { Length: > 5 } locals
            || locals[ArroyoHostilityProfile.CaughtVariable] != 0) return;
        RunTownsfolkRemark(torr, program, "Node021");
        locals[ArroyoHostilityProfile.CaughtVariable] = ArroyoHostilityProfile.Caught;
        _scriptLocals[(CurrentMap, torr.Header.Sid)] = locals;
        TempleRevision++;
    }
}
