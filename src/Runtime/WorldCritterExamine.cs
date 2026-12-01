using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public enum CritterExamineStatus { Ready, Busy, NoCritter }

/// <summary>What examining a critter showed: the lines for the message log (display_msg, or the PRO description).</summary>
public sealed record CritterExamine(CritterExamineStatus Status, string[] Lines);

/// <summary>
/// CE <c>_obj_examine</c> for a critter: its script's description_p_proc runs first; when it does not override (or the
/// remake does not hold the program, or the run leaves the verified subset), the PRO description (pro_crit.msg, the
/// MessageId + 1 line) is shown, or proto.msg 493 ("You see nothing out of the ordinary.") without one. Not covered:
/// the health line CE adds for a critter (<c>_obj_examine_func</c>).
/// </summary>
public sealed partial class WorldSession
{
    private const int NothingSpecialMessage = 493;
    /// <summary>scripts.lst index of kcdunbra (kladwtwn's SID 1389 − 1), whose declared locals the pen's herd uses.</summary>
    private const int RustledScriptIndex = 1388;

    public CritterExamine ExamineCritter(string key)
    {
        if (_talk != null) return new(CritterExamineStatus.Busy, Array.Empty<string>());
        if (Current.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } source || source.Header.Pid >> 24 != 1)
            return new(CritterExamineStatus.NoCritter, Array.Empty<string>());
        MapObject critter = EffectiveObject(CurrentMap, source);
        if ((critter.Header.Flags & HexNavigation.Hidden) != 0 || !HexNavigation.Valid(critter.Header.Tile))
            return new(CritterExamineStatus.NoCritter, Array.Empty<string>());
        if (ScriptProfile() is { } profile && ExamineProgram(source) is { } program
            && program.Procedures.Any(p => p.Name == "description_p_proc"))
        {
            var talk = new ScriptTalk(this, profile, critter, program);
            talk.Machine.Start("description_p_proc");
            if (talk.Machine.Stop == IntDialogueStop.Halted && talk.Overridden && talk.Commit() == null)
            {
                ScriptTalkView view = talk.View();
                QueueScriptFloats(critter.Key, view.Floats);
                TempleRevision++;
                return new(CritterExamineStatus.Ready, view.Lines);
            }
        }
        return new(CritterExamineStatus.Ready, new[] { PrototypeDescription(critter) });
    }

    /// <summary>The verified program behind a critter: a pinned Klamath brahmin, else its MAP script when the profile holds it.</summary>
    private IntProgram? ExamineProgram(MapObject critter)
    {
        if (KlamathBrahmin(CurrentMap, critter) is { Program: var brahmin }) return brahmin;
        if (critter.Header.Sid == -1 || Current.Map.FindScriptBinding(critter.Header.Sid) is not { } binding
            || ScriptProfile()?.SkillProgram(binding.Program.Path) is not { } program || program.Source.Sha256 != binding.Program.Sha256) return null;
        return program;
    }

    private string PrototypeDescription(MapObject critter)
    {
        ScriptDialogueProfile? profile = ScriptProfile();
        string? text = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid) is { } proto
            ? profile?.GameMessage("pro_crit", proto.MessageId + 1) : null;
        return !string.IsNullOrWhiteSpace(text) ? text! : profile?.GameMessage("proto", NothingSpecialMessage) ?? "";
    }

    /// <summary>A script's local block: a created critter keeps its own (<see cref="SavedSpawnedCritter.Locals"/>).</summary>
    private int[]? ScriptLocalBlock(int map, MapObject npc) =>
        SpawnedCritter(map, npc.Key) is { } spawned ? SpawnedLocals(spawned) : LocalBlock(map, npc.Header.Sid);

    private void CommitScriptLocals(int map, MapObject npc, int[] locals)
    {
        if (SpawnedCritter(map, npc.Key) is { } spawned)
        {
            if (!locals.SequenceEqual(SpawnedLocals(spawned) ?? Array.Empty<int>())) SetSpawnedCritter(spawned with { Locals = locals.ToArray() });
            return;
        }
        if (!locals.SequenceEqual(LocalBlock(map, npc.Header.Sid) ?? Array.Empty<int>())) _scriptLocals[(map, npc.Header.Sid)] = locals;
    }

    /// <summary>The saved block, or scripts.lst's declared count of zeros for a critter created with a script (the pen's herd).</summary>
    private int[]? SpawnedLocals(SavedSpawnedCritter critter) => critter.Locals?.ToArray()
        ?? (RustledBrahmin(critter) && ScriptProfile()?.DeclaredLocals(RustledScriptIndex) is int count and >= 0 and <= 64 ? new int[count] : null);
}
