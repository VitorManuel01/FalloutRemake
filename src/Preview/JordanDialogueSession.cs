using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

namespace FalloutRemake.Preview;

/// <summary>
/// acjordan's Node002 in the original dialogue screen (<see cref="NpcDialogueWindow"/>, classic header): 103 with
/// 104 Sure / 105 No thanks; Sure runs <see cref="WorldSession.TrainWithJordan"/> and answers 107 with 108 to leave.
/// Nothing is applied before the player picks Sure; a refused training closes the window with its reason.
/// </summary>
public sealed class JordanDialogueSession : INpcDialogueSession
{
    private readonly Func<int, string, string> _line;
    private readonly Func<JordanTrainingStatus> _train;
    private readonly Action<JordanTrainingStatus> _trained;
    private readonly List<NpcDialogueTranscriptEntry> _transcript = new();
    private int _node; // 0 = Node002 (offer), 1 = after training, 2 = closed

    public ArroyoNpcSpec Npc { get; }
    public string ExamineText { get; }
    public bool SupportsBarter => false;
    public IReadOnlyList<NpcDialogueTranscriptEntry> Transcript => _transcript;

    public JordanDialogueSession(ArroyoNpcSpec npc, Func<int, string, string> line, Func<JordanTrainingStatus> train, Action<JordanTrainingStatus> trained)
    {
        Npc = npc; ExamineText = npc.Subtitle; _line = line; _train = train; _trained = trained;
        Record();
    }

    public NpcDialogueNodeView Current => _node switch
    {
        0 => new("jordan:002", _line(103, "I can show you a few tricks."), null, CameronHeadMood.Neutral,
            new[] { new NpcDialogueOption(0, _line(104, "Sure.")), new NpcDialogueOption(1, _line(105, "No, thanks."), true) }),
        1 => new("jordan:trained", _line(107, "You're a swift student."), null, CameronHeadMood.Neutral,
            new[] { new NpcDialogueOption(0, _line(108, "Thanks, Jordan."), true) }),
        _ => new("jordan:end", "", null, CameronHeadMood.Neutral, Array.Empty<NpcDialogueOption>(), Closed: true),
    };

    public bool Choose(int optionIndex)
    {
        if (_node >= 2 || optionIndex < 0 || optionIndex >= Current.Options.Count) return false;
        _transcript.Add(new NpcDialogueTranscriptEntry("Escolhido", Current.Options[optionIndex].Text));
        if (_node == 1 || optionIndex == 1) { _node = 2; return true; }
        JordanTrainingStatus status = _train();
        _trained(status);
        _node = status == JordanTrainingStatus.Ready ? 1 : 2;
        Record();
        return true;
    }

    /// <summary>The training is applied once; the talk is not replayed.</summary>
    public void Restart() { }

    private void Record()
    {
        if (!Current.Closed) _transcript.Add(new NpcDialogueTranscriptEntry(Npc.DisplayName, Current.ReplyText));
    }
}
