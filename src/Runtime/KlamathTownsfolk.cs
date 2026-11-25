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
    public static readonly IReadOnlySet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Bob, Jenny, Aldo, Sally };
}
