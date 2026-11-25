using System;
using System.Collections.Generic;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 21: Downtown's townsfolk whose RPU conversations run through the audited interpreter (kcbob Whiskey Bob,
/// kcjenny, kcaldo, kcsally). Their pinned copies are listed with the other optional Klamath programs.
/// </summary>
public static class KlamathTownsfolk
{
    public const string Bob = "scripts/kcbob.int", Jenny = "scripts/kcjenny.int", Aldo = "scripts/kcaldo.int", Sally = "scripts/kcsally.int";
    // Slice 22: Downtown's citizens, children, bar girls and customers, the dog Yellow, hcsulvan, and the Mall's trappers.
    public const string Citizen = "scripts/kcitizen.int", Child = "scripts/kchild.int", BarGirl = "scripts/kcbgirl.int",
        BuckhornCustomer = "scripts/kcbhcust.int", GoldenGeckoCustomer = "scripts/kcggcust.int", Yellow = "scripts/kcyellow.int",
        Sulvan = "scripts/hcsulvan.int", Trapper = "scripts/kctrapr.int";
    public static readonly IReadOnlySet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { Bob, Jenny, Aldo, Sally, Citizen, Child, BarGirl, BuckhornCustomer, GoldenGeckoCustomer, Yellow, Sulvan, Trapper };
    /// <summary>The slice 21 set: saves from before slice 22 carry the profile fingerprint with only these four.</summary>
    public static readonly IReadOnlySet<string> FirstPrograms = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Bob, Jenny, Aldo, Sally };
}
