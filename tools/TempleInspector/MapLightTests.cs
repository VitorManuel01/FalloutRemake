using System;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>KLA-001 map light: CE's date and hour, and set_light_level's mapping to the ambient intensity.</summary>
internal static class MapLightTests
{
    public static void Run(Action<string, Action> check)
    {
        check("KLA-001 map light follows CE's game date, hour and set_light_level intensity mapping", () =>
        {
            // The game starts on 25 July at 08:24 (302400 ticks); a day is 864000 ticks.
            Assert(MapLight.Month(CriticalRules.GameStartTicks) == 7 && MapLight.Hour(CriticalRules.GameStartTicks) == 824);
            Assert(MapLight.Month(CriticalRules.GameStartTicks + 6 * CriticalRules.TicksPerDay) == 7);
            Assert(MapLight.Month(CriticalRules.GameStartTicks + 7 * CriticalRules.TicksPerDay) == 8);
            Assert(MapLight.Month(CriticalRules.GameStartTicks + 160 * CriticalRules.TicksPerDay) == 1);
            Assert(MapLight.Hour(CriticalRules.GameStartTicks + 14 * 36000) == 2224);
            // opSetLightLevel: 50 is the midpoint; each half scales from its lower bound; light.cc clamps to [1/4, 1].
            Assert(MapLight.Intensity(50) == .625f && MapLight.Intensity(100) == 1f && MapLight.Intensity(0) == .25f);
            Assert(Math.Abs(MapLight.Intensity(49) - (16384 + 49 * 24576 / 100) / 65536f) < 1e-6f);
            Assert(MapLight.Intensity(51) > MapLight.Intensity(50) && MapLight.Intensity(108) == 1f);
            // Night Vision adds 65536 / 5 a rank before the clamp.
            Assert(Math.Abs(MapLight.Intensity(49, 1) - (16384 + 49 * 24576 / 100 + 13107) / 65536f) < 1e-6f && MapLight.Intensity(100, 1) == 1f);
        });
    }

    private static void Assert(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Map light expectation failed.");
    }
}
