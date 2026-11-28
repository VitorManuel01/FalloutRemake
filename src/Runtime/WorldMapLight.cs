using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001: the day and night light of the Klamath maps. Every Klamath map script's <c>map_update_p_proc</c> (RPU copies,
/// pinned by size and hash) only computes a light level from <c>get_month</c>, <c>game_time_hour</c> and the dude's
/// elevation and passes it to <c>set_light_level</c>. <see cref="Run"/> executes that bytecode with a closed opcode subset
/// (pushes, jumps, arithmetic, comparisons) and refuses anything else, so no other script effect can run.
/// CE runs map_update_p_proc on map entry and every 600 ticks (mapUpdateEventProcess); the level here follows the minute.
/// </summary>
public static class MapLight
{
    /// <summary>The map scripts whose map_update_p_proc is the light routine (Downtown, Mall, Rat Caves, Toxic Caves,
    /// Trapping Caves, Grazing, Canyon).</summary>
    public static readonly IReadOnlyDictionary<int, (string Program, int Size, string Sha256)> Scripts = new Dictionary<int, (string, int, string)>
    {
        [9] = ("scripts/kladwtwn.int", 11982, "5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C"),
        [10] = ("scripts/klamall.int", 2066, "3F2883BE25E8DE53A678EA0186501A57794ED2F2CE0662250A554AAC04E56F11"),
        [11] = ("scripts/klaratcv.int", 616, "B34D6D6F2897D5ED43D2C00482906884458D41B0203FFB51DBE75CE4FC52C0E9"),
        [12] = ("scripts/klatoxcv.int", 6582, "E148431AC0163EFB92436B84385444A443CD1CA5D910BFCC581EDD6BF8E90184"),
        [13] = ("scripts/klatrap.int", 1994, "8E46C921913E32011673A1325E7E031B8EECB38F638D8DAAAFF5FEB05178C87B"),
        [14] = ("scripts/klagraz.int", 3250, "1AA8B101024CC4CBECB93CC5458E8B7C9EC2E950FA37EFC5E5D1DB337A1DB402"),
        [48] = ("scripts/klacanyn.int", 1960, "58FB45369A59E1D6D228FC5F7216941B7F4CF13CE5D71CAEA9D8A735BCF4B3F3"),
    };

    /// <summary>CE light.h: LIGHT_INTENSITY_MIN (65536 / 4) and LIGHT_INTENSITY_MAX; light.cc: Night Vision adds 65536 / 5 a rank.</summary>
    public const int IntensityMin = 65536 / 4, IntensityMax = 65536, NightVisionBonus = 65536 / 5;

    private static readonly int[] DaysPerMonth = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
    // The original's start date (25 July 2241): CE's start month 6 (0-based) and start day 24.
    private const int StartMonth = 6, StartDay = 24;

    /// <summary>CE gameTimeGetDate's month (1..12) for a tick count.</summary>
    public static int Month(long gameTime)
    {
        int month = StartMonth;
        int day = (int)((uint)gameTime / Combat.CriticalRules.TicksPerDay + StartDay) % 365;
        while (day >= DaysPerMonth[month]) { day -= DaysPerMonth[month]; month = (month + 1) % 12; }
        return month + 1;
    }

    /// <summary>CE gameTimeGetHour: hhmm.</summary>
    public static int Hour(long gameTime) { uint minutes = (uint)gameTime / 600; return (int)(100 * (minutes / 60 % 24) + minutes % 60); }

    /// <summary>CE opSetLightLevel then lightSetAmbientIntensity: the level (50 is the midpoint exactly; below and above it
    /// each half scales from its lower bound), plus Night Vision, clamped; as a fraction of full daylight.</summary>
    public static float Intensity(int level, int nightVisionRank = 0)
    {
        const int middle = (IntensityMin + IntensityMax) / 2;
        int intensity = level == 50 ? middle
            : level > 50 ? middle + level * (IntensityMax - middle) / 100
            : IntensityMin + level * (middle - IntensityMin) / 100;
        return Math.Clamp(intensity + nightVisionRank * NightVisionBonus, IntensityMin, IntensityMax) / (float)IntensityMax;
    }

    /// <summary>The level map_update_p_proc sets for this month, hour (hhmm) and dude elevation; null if the procedure is
    /// missing, sets no level, or uses an opcode outside the light subset.</summary>
    public static int? Run(IntProgram program, int month, int hour, int dudeElevation) => Compile(program) is { } routine ? routine.Run(month, hour, dudeElevation) : null;

    /// <summary>The map_update_p_proc of a program, decoded once; null without one.</summary>
    public static MapLightRoutine? Compile(IntProgram program)
    {
        IntProcedure? update = program.Procedures.FirstOrDefault(p => p.Name == "map_update_p_proc");
        return update == null ? null : new MapLightRoutine(update.BodyOffset, program.ProcedureInstructions(update.Index).ToDictionary(i => i.Offset));
    }
}

/// <summary>A decoded map_update_p_proc light routine (<see cref="MapLight"/>).</summary>
public sealed class MapLightRoutine
{
    private readonly int _start;
    private readonly IReadOnlyDictionary<int, IntInstruction> _code;
    private readonly Dictionary<int, int?> _daylight = new();
    internal MapLightRoutine(int start, IReadOnlyDictionary<int, IntInstruction> code) { _start = start; _code = code; }

    /// <summary>The brightest level the routine sets at this elevation over a whole year (the level the 3D scene was
    /// calibrated for: a cave that is always at 49 is never dimmed further).</summary>
    public int? Daylight(int dudeElevation)
    {
        if (_daylight.TryGetValue(dudeElevation, out int? known)) return known;
        int? best = null;
        for (int month = 1; month <= 12; month++)
            for (int minute = 0; minute < 1440; minute++)
            {
                if (Run(month, minute / 60 * 100 + minute % 60, dudeElevation) is not int level) { _daylight[dudeElevation] = null; return null; }
                best = Math.Max(best ?? int.MinValue, level);
            }
        return _daylight[dudeElevation] = best;
    }

    public int? Run(int month, int hour, int dudeElevation)
    {
        var code = _code;
        var stack = new Stack<int>();
        int? level = null;
        const int Dude = int.MinValue;
        int pc = _start;
        for (int steps = 0; steps < 10000; steps++)
        {
            if (!code.TryGetValue(pc, out IntInstruction? op)) return null;
            pc += op.Length;
            int Pop() => stack.Count > 0 ? stack.Pop() : throw new InvalidOperationException();
            void Binary(Func<int, int, int> f) { int b = Pop(), a = Pop(); stack.Push(f(a, b)); }
            try
            {
                switch (op.Opcode)
                {
                    case 0xC001: stack.Push(op.OperandBits ?? 0); break;
                    case 0x802B: break; // push_base: the procedure's frame.
                    case 0x8118: stack.Push(month); break;
                    case 0x80F6: stack.Push(hour); break;
                    case 0x80BF: stack.Push(Dude); break;
                    case 0x80EC: if (Pop() != Dude) return null; stack.Push(dudeElevation); break;
                    case 0x8033: Binary((a, b) => a == b ? 1 : 0); break;
                    case 0x8034: Binary((a, b) => a != b ? 1 : 0); break;
                    case 0x8035: Binary((a, b) => a <= b ? 1 : 0); break;
                    case 0x8036: Binary((a, b) => a >= b ? 1 : 0); break;
                    case 0x8037: Binary((a, b) => a < b ? 1 : 0); break;
                    case 0x8038: Binary((a, b) => a > b ? 1 : 0); break;
                    case 0x8039: Binary((a, b) => a + b); break;
                    case 0x803A: Binary((a, b) => a - b); break;
                    case 0x803B: Binary((a, b) => a * b); break;
                    case 0x803E: Binary((a, b) => a != 0 && b != 0 ? 1 : 0); break;
                    case 0x803F: Binary((a, b) => a != 0 || b != 0 ? 1 : 0); break;
                    // if: the condition on top, the else address below it.
                    case 0x802F: { int condition = Pop(), target = Pop(); if (condition == 0) pc = target; break; }
                    case 0x8004: pc = Pop(); break;
                    case 0x80E9: level = Pop(); break;
                    // The epilogue (push 0; d_to_a; ...): the routine is done.
                    case 0x800D: return level;
                    default: return null;
                }
            }
            catch (InvalidOperationException) { return null; }
        }
        return null;
    }
}

public sealed partial class WorldSession
{
    private readonly Dictionary<int, MapLightRoutine?> _lightRoutines = new();

    private MapLightRoutine? CurrentLightRoutine()
    {
        if (OnWorldMap || !MapLight.Scripts.TryGetValue(CurrentMap, out var pinned) || ScriptProfile()?.ReadProgram is not { } read) return null;
        if (!_lightRoutines.TryGetValue(CurrentMap, out MapLightRoutine? routine))
        {
            IntProgram? program;
            try { program = read(pinned.Program); }
            catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or KeyNotFoundException) { program = null; }
            routine = program != null && program.Source.Size == pinned.Size && program.Source.Sha256 == pinned.Sha256 ? MapLight.Compile(program) : null;
            _lightRoutines[CurrentMap] = routine;
        }
        return routine;
    }

    /// <summary>The light level (0..100) the current Klamath map's script sets now, or null where none is verified.</summary>
    public int? MapLightLevel => CurrentLightRoutine()?.Run(MapLight.Month(_gameTime), MapLight.Hour(_gameTime), Location.Elevation);

    /// <summary>
    /// How much of the 3D scene's calibrated light to keep: the CE ambient intensity of the level the script sets now over
    /// that of the brightest level it sets on this elevation (both with Night Vision). 1 where no script sets the light,
    /// and always 1 on a map whose level never changes (the caves).
    /// </summary>
    public float MapLightFactor
    {
        get
        {
            // map_update_p_proc runs once a game minute: the factor only changes with the minute, the map or the elevation.
            int nightVision = Perks.Rank(Perk.NightVision);
            var key = (CurrentMap, Location.Elevation, _gameTime / 600, nightVision, OnWorldMap);
            if (_lightFactor is { } cached && cached.Key == key) return cached.Factor;
            float factor = 1f;
            if (CurrentLightRoutine() is { } routine && MapLightLevel is int level && routine.Daylight(Location.Elevation) is int daylight)
                factor = MapLight.Intensity(level, nightVision) / MapLight.Intensity(daylight, nightVision);
            _lightFactor = (key, factor);
            return factor;
        }
    }
    private ((int Map, int Elevation, long Minute, int NightVision, bool WorldMap) Key, float Factor)? _lightFactor;
}
