using System;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// AI audit: the tail of Mynoc's critter_p_proc on the bridge (acmynoc.int, RPU @3206, Vanilla @4804, both pinned by
/// <see cref="ScriptDialogueProfile"/>): after the attack branches (LVAR 5 == 2, GVAR 7), when GVAR 531
/// (GVAR_TALKED_TO_ELDER) is 0, he sees the dude and his own tile is on screen (tile_is_visible), GVAR 531 = 1 and
/// float_msg(self, message_str(10, 500), 8): "Have you talked to the Elder yet?". The global is the one the Elder's
/// dialogue reads, so the reminder counts as having talked to her, as in the original. tile_is_visible is a screen test:
/// the presentation passes it in.
/// </summary>
public static class ArroyoMynoc
{
    public const string Program = "scripts/acmynoc.int";
    public const int Map = 5, TalkedToElder = 531, Messages = 10, Reminder = 500, Color = 8;
}

public sealed partial class WorldSession
{
    /// <summary>The verified Mynoc of the bridge (either pinned copy), living and drawn; null otherwise.</summary>
    public MapObject? BridgeMynoc()
    {
        if (CurrentMap != ArroyoMynoc.Map || ScriptProfile()?.Program(ArroyoMynoc.Program) is not { } program
            || !(ScriptDialogueProfile.Programs.TryGetValue(ArroyoMynoc.Program, out var vanilla) && program.Source.Sha256 == vanilla.Sha256
                || ScriptDialogueProfile.RpuPrograms.TryGetValue(ArroyoMynoc.Program, out var rpu) && program.Source.Sha256 == rpu.Sha256)) return null;
        var binding = Current.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == ArroyoMynoc.Program && b.Program.Sha256 == program.Source.Sha256);
        if (binding == null) return null;
        MapObject? source = Current.Map.AllObjects.FirstOrDefault(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1);
        if (source == null || IsDefeated(CurrentMap, source.Key)) return null;
        MapObject mynoc = EffectiveObject(CurrentMap, source);
        return HexNavigation.Valid(mynoc.Header.Tile) && (mynoc.Header.Flags & HexNavigation.Hidden) == 0 ? mynoc : null;
    }

    /// <summary>
    /// Mynoc's reminder (<see cref="ArroyoMynoc"/>), run out of combat and dialogue with <paramref name="tileOnScreen"/> from the
    /// presentation: the floated line once GVAR 531 was set, or null when the script does not reach it.
    /// </summary>
    public string? MynocBridgeReminder(bool tileOnScreen)
    {
        if (!tileOnScreen || InCombat || _talk != null || BridgeMynoc() is not { } mynoc) return null;
        // The attack branches come first: the caught thief (LVAR 5 == 2) and GVAR 7 start a fight, not a reminder.
        if (GlobalValue(ArroyoHostilityProfile.EnemyGlobal) == 1
            || LocalBlock(CurrentMap, mynoc.Header.Sid)?.ElementAtOrDefault(ArroyoHostilityProfile.CaughtVariable) == ArroyoHostilityProfile.Caught) return null;
        if (GlobalValue(ArroyoMynoc.TalkedToElder) != 0 || !CritterSeesDude(mynoc)) return null;
        _scriptGlobals[ArroyoMynoc.TalkedToElder] = 1;
        TempleRevision++;
        return ScriptProfile()!.Message(ArroyoMynoc.Messages, ArroyoMynoc.Reminder);
    }
}
