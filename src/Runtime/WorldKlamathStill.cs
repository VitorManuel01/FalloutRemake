using System;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>Outcome of using a carried item on scripted scenery: the script's log lines and the XP it gave.</summary>
public enum SceneryItemUseStatus { Ready, NoScript, NoItem, Busy, InCombat, Unsupported }
public sealed record SceneryItemUse(SceneryItemUseStatus Status, string[] Lines, int Experience = 0, string? Problem = null, bool Died = false);

/// <summary>
/// KLA-001 slice 34: Whiskey Bob's still in the Trapping Caves (map 13, hex 20131, the pinned RPU kstill.int). Its
/// use_obj_on_p_proc takes Firewood (PID 286): with GVAR 198 = 1 (Bob's errand) the wood is used up; more than 24 hours
/// after Bob asked (game_time / 36000 - GVAR 458 > 24) the whiskey has gone bad (GVAR 198 = 3, msg 130), otherwise the
/// still runs (GVAR 198 = 2, 100 XP, GVAR 48 + 5, karma + 10 with the karma titles redone, msgs 110/111). Other states
/// print 160 (not asked yet), 150 (GVAR 198 = 4, broken) or 140 (already fueled); other items print 120.
/// </summary>
internal static class KlamathStill
{
    internal const string Program = "scripts/kstill.int";
    internal const int Size = 1872;
    internal const string Hash = "491A61EB23CD3ABDE8E21C59FD5DFDC94758F4B7D647C871ED7D422FF32C6F64";
    internal const int Map = 13, FirewoodPid = 286, ErrandGlobal = 198, AskedHourGlobal = 458;
}

public sealed partial class WorldSession
{
    private (MapObject Still, IntProgram Program)? KlamathStillUse(string key)
    {
        if (CurrentMap != KlamathStill.Map || ScriptProfile()?.StillProgram is not { } program) return null;
        MapObject? still = Current.Map.FindObject(key);
        if (still == null || still.Header.Pid >> 24 != 2 || still.Header.Sid == -1) return null;
        return Current.Map.FindScriptBinding(still.Header.Sid)?.Program is { Path: KlamathStill.Program, Size: KlamathStill.Size, Sha256: KlamathStill.Hash }
            ? (still, program) : null;
    }

    /// <summary>The scenery runs a use_obj_on_p_proc for carried items (Whiskey Bob's still).</summary>
    public bool AcceptsItemUse(string sceneryKey) => KlamathStillUse(sceneryKey) != null || KlamathNukaMachine(sceneryKey) != null
        || BrahminDrinking(CurrentMap, sceneryKey) != null || DungAt(sceneryKey) != null;

    /// <summary>CE actionUseItemOn for the dude: the scenery's use_obj_on_p_proc with the item (obj_being_used_with).</summary>
    public SceneryItemUse UseItemOnScenery(CarriedItem item, string sceneryKey, bool moving)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (InCombat) return new(SceneryItemUseStatus.InCombat, Array.Empty<string>());
        if (moving || _talk != null) return new(SceneryItemUseStatus.Busy, Array.Empty<string>());
        if (!Carried.Any(c => c.Map == item.Map && c.OwnerKey == item.OwnerKey && c.Source.Key == item.Source.Key && c.Quantity > 0))
            return new(SceneryItemUseStatus.NoItem, Array.Empty<string>());
        if (KlamathNukaMachine(sceneryKey) is { } machine) return UseNukaMachine(machine, item);
        // The brahmins of Arroyo and Klamath (a critter, not scenery: the same actionUseItemOn), and the piles they drop.
        if (BrahminDrinking(CurrentMap, sceneryKey) is { } feeding) return GiveBrahminDrink(item, feeding);
        if (DungAt(sceneryKey) is { } dung) return ShovelDung(item, dung);
        if (KlamathStillUse(sceneryKey) is not { } use) return new(SceneryItemUseStatus.NoScript, Array.Empty<string>());
        int xp = Experience;
        var talk = new ScriptTalk(this, ScriptProfile()!, use.Still, use.Program) { UsedItemPid = item.Source.Header.Pid };
        _talk = talk;
        talk.Machine.Start("use_obj_on_p_proc");
        ScriptTalkView view = Settle(talk);
        _talk = null;
        if (view.Stop != IntDialogueStop.Halted)
            return new(SceneryItemUseStatus.Unsupported, view.Lines, 0, view.Problem ?? talk.Machine.UnsupportedReason);
        return new(SceneryItemUseStatus.Ready, view.Lines, Experience - xp);
    }
}
