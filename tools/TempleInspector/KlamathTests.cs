using System.IO;
using FalloutRemake.TempleInspector;

/// <summary>KLA-001: the city.txt entrance parser of the Klamath audit.</summary>
internal static class KlamathTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(Action<string, Action> check)
    {
        check("KLA-001 city.txt entrances: only the asked area, state/position/lookup/start kept, comments dropped, a malformed line refused", () =>
        {
            const string city = "[Area 01]\nentrance_0=On,1,2,Arroyo Village,-1,-1,0\n"
                + "[Area 02]                ; Klamath\narea_name=Klamath\nentrance_0=On,309,203,Klamath Downtown,-1,-1,0 ; town\n"
                + "entrance_3=Off,292,315,Klamath Trapping Caves,0,14289,2\n[Area 03]\nentrance_0=On,5,5,Den Business,-1,-1,0\n";
            var e = KlamathAudit.Entrances(city, 2);
            Assert(e.Count == 2 && e[0] == new KlamathAudit.CityEntrance(0, true, 309, 203, "Klamath Downtown", -1, -1, 0)
                && e[1] == new KlamathAudit.CityEntrance(3, false, 292, 315, "Klamath Trapping Caves", 0, 14289, 2), "The Klamath entrances were not read as written.");
            Assert(KlamathAudit.Entrances(city, 9).Count == 0, "An absent area yielded entrances.");
            bool refused = false;
            try { KlamathAudit.Entrances("[Area 02]\nentrance_0=On,1,2,Klamath Downtown\n", 2); } catch (InvalidDataException) { refused = true; }
            Assert(refused, "A short entrance line was accepted.");
        });
    }
}
