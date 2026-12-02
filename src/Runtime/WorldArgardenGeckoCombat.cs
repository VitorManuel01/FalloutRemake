using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// AI audit: acgecko's combat_p_proc (RPU @1026, Vanilla @3008; both copies pinned by hash through
/// <see cref="ArroyoGeckoProfile.Verify"/>). CE's _combat_attack runs the attacker's combat_p_proc with fixed_param 2 after
/// each hit (DAM_HIT, damage of 0 or more), with scriptSetObjects(attacker, nullptr, defender): source_obj is null. So:
/// <list type="bullet">
/// <item>if (random(0,100) == 1): with the script's variable (0 in RPU, 19 in Vanilla) at 0, source_obj == dude_obj is never
/// true, and the else shows display_msg(message_str(200, 101) + obj_name(source_obj)): "The gecko sneers at " and, the
/// object being null, CE opGetObjectName's static _strName, the last name any script's obj_name returned ("&lt;Critter&gt;"
/// until one did; <see cref="WorldSession.LastObjectName"/>). Message 100 and the variable's 1 are unreachable.</item>
/// </list>
/// The roll uses the fight's random, as CE's single generator does at that point. Not covered: a gecko hit among a burst's
/// extra targets (geckos only bite).
/// </summary>
public sealed partial class WorldSession
{
    internal const string NullObjectName = "<Critter>";
    /// <summary>CE's _strName: the last name an obj_name returned in a script (not saved; reset with a new game).</summary>
    internal string LastObjectName { get; set; } = NullObjectName;
    private const int GeckoSneerList = ArroyoGeckoProfile.Sid, GeckoSneer = 101;

    private void BeginArgardenGeckoCombat(CombatSession fight)
    {
        if (CurrentMap != ArroyoSmokeProfile.GardenMap || ScriptProfile() is not { GeckosVerified: true } profile) return;
        var geckos = fight.Combatants.Where(c => SpawnedCritter(CurrentMap, c.Id) is { Unscripted: false, Pid: ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid })
            .Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (geckos.Count == 0) return;
        string sneer = profile.Message(GeckoSneerList, GeckoSneer);
        fight.HitRemark = (attacker, _) => geckos.Contains(attacker.Id) && fight.Random.Between(0, 100) == 1 ? sneer + LastObjectName : null;
    }
}
