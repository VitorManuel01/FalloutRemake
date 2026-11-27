using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 28: Klamath's bulletin board (Downtown, hex 25086), scenery bound to the RPU <c>ksbboard.int</c>. Its
/// <c>use_p_proc</c> opens a conversation: <c>start_gdialog(265, self, 4, -1, -1)</c>, then <c>Node009</c> for a dude with
/// IQ under 4 and <c>Node001</c> otherwise. <c>Node001</c> hides Slim's rat notice (option 160, <c>Node006</c>) once GVAR 390
/// is 2 and Smiley's missing-person notice (option 180, <c>Node004</c>) unless GVAR 197 is at most 1 or 4; <c>Node004</c>
/// sets GVAR 465 to 1.
/// Only the pinned RPU copy runs; another copy leaves the board as plain scenery.
/// </summary>
internal static class KlamathBoard
{
    internal const string Program = "scripts/ksbboard.int";
    internal const int Size = 2302;
    internal const string Hash = "1DDA6BC1FFB30B02AEBFED05400EC1AA0E9C09D6CC81CD774BDA7274A68BC19A";
}

/// <summary>
/// KLA-001 slice 35: the Mall's broken Highwayman (hex 24677, the pinned RPU kscorveg.int). Its use_p_proc, once (LVAR 0):
/// create_object(254 Fuel Cell Regulator) into the dude's inventory, message 130 and 200 XP. Its examine (zamin_it) and
/// repair (Repair skill or the regulator, repair_it) only print messages: nothing on the car changes.
/// </summary>
internal static class KlamathCorvega
{
    internal const string Program = "scripts/kscorveg.int";
    internal const int Size = 1766, RegulatorPid = 254, Experience = 200;
    internal const string Hash = "1FD8FF5A177591EA9D3989497D9EAB38C8252B963529A34E842584EF0997D0D7";
}

public sealed partial class WorldSession
{
    private (MapObject Board, IntProgram Program)? KlamathBoardUse(string key)
    {
        if (ScriptProfile() is not { } profile) return null;
        MapObject? board = Current.Map.FindObject(key);
        if (board == null || board.Header.Pid >> 24 != 2 || board.Header.Sid == -1) return null;
        return (CurrentMap, Current.Map.FindScriptBinding(board.Header.Sid)?.Program) switch
        {
            (PrologueWorldMap.Downtown, { Path: KlamathBoard.Program, Size: KlamathBoard.Size, Sha256: KlamathBoard.Hash })
                when profile.BoardProgram is { } program => (board, program),
            // KLA-001 slice 35: the Mall's Highwayman.
            (PrologueWorldMap.Mall, { Path: KlamathCorvega.Program, Size: KlamathCorvega.Size, Sha256: KlamathCorvega.Hash })
                when profile.CorvegaProgram is { } program => (board, program),
            _ => null,
        };
    }

    /// <summary>The scenery runs a conversation from its use_p_proc (Klamath's bulletin board).</summary>
    public bool HasScriptedUse(string key) => KlamathBoardUse(key) != null;

    /// <summary>Runs the scenery's use_p_proc as a conversation (same staging and choices as <see cref="BeginScriptTalk"/>).</summary>
    public ScriptTalkView? BeginScriptUse(string key, bool moving)
    {
        if (_talk != null || moving || InCombat || KlamathBoardUse(key) is not { } use) return null;
        var talk = new ScriptTalk(this, ScriptProfile()!, use.Board, use.Program);
        _talk = talk;
        talk.Machine.Start("use_p_proc");
        return Settle(talk);
    }
}
