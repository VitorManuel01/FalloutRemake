using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

namespace FalloutRemake.Preview;

/// <summary>
/// <see cref="NpcDialogueWindow"/> driven by an NPC's own audited INT (<see cref="WorldSession.BeginScriptTalk"/>): every
/// reply and option is the script's, nothing is applied before it halts, and the voice of a reply is the <c>{audio}</c>
/// key of its <c>.msg</c> row (the Elder's and Hakunin's Talking Heads). gsay_message's line shows a single [Mais].
/// The head's mood follows CE (<see cref="TalkingHeadMoodRules"/>): the speaker's LVAR 0 at start_gdialog, then one step
/// per chosen option's reaction; <see cref="TalkingHeadView"/> plays the transition between moods.
/// An NPC without a head (Nagor, Morlis, Mynoc, Lucas) uses the same window with its classic header, as CE's gdialog does.
/// BARTER (CE gdialog's button) is offered while the script waits on a choice and the critter can trade.
/// </summary>
public sealed class ScriptNpcDialogueSession : INpcDialogueSession
{
    private readonly WorldSession _world;
    private readonly MessageTextFile? _messages;
    private readonly List<NpcDialogueTranscriptEntry> _transcript = new();
    private readonly Action<ScriptTalkView> _finished;
    private ScriptTalkView _view;
    private int _node;
    private CameronHeadMood _mood;
    public CameronHeadMood Mood => _mood;

    public ArroyoNpcSpec Npc { get; }
    public string ExamineText { get; }
    private readonly Func<bool>? _canBarter;
    public bool SupportsBarter => _view.Open && _view.Stop == IntDialogueStop.AwaitingChoice && _canBarter?.Invoke() == true;
    public IReadOnlyList<NpcDialogueTranscriptEntry> Transcript => _transcript;

    public ScriptNpcDialogueSession(WorldSession world, ArroyoNpcSpec npc, ScriptTalkView first, MessageTextFile? messages, Action<ScriptTalkView> finished,
        Func<bool>? canBarter = null)
    {
        _world = world; Npc = npc; _messages = messages; _finished = finished; _view = first; _canBarter = canBarter;
        ExamineText = npc.Subtitle;
        _mood = first.HeadReaction is int value ? TalkingHeadMoodRules.Initial(value) : CameronHeadMood.Neutral;
        Record();
    }

    public NpcDialogueNodeView Current => new($"int:{_node}", _view.Reply, Voice(_view.ReplyMessage), _mood,
        _view.Stop == IntDialogueStop.AwaitingMessage ? new[] { new NpcDialogueOption(0, "[Mais]") }
            : _view.Options.Select((o, i) => new NpcDialogueOption(i, o)).ToArray(),
        Closed: !_view.Open);

    public bool Choose(int optionIndex)
    {
        if (!_view.Open) return false;
        bool more = _view.Stop == IntDialogueStop.AwaitingMessage;
        if (!more && (optionIndex < 0 || optionIndex >= _view.Options.Length)) return false;
        if (!more) _transcript.Add(new NpcDialogueTranscriptEntry("Escolhido", _view.Options[optionIndex]));
        if (!more && optionIndex < _view.OptionReactions.Length) _mood = TalkingHeadMoodRules.AfterChoice(_mood, _view.OptionReactions[optionIndex]);
        ScriptTalkView? next = _world.ChooseScriptTalk(more ? 0 : optionIndex);
        if (next == null) return false;
        _view = next; _node++;
        Record();
        if (!next.Open) _finished(next);
        return true;
    }

    /// <summary>A script talk cannot be replayed: its staged effects belong to the run that began it.</summary>
    public void Restart() { }

    private void Record()
    {
        if (_view.Open && _view.Reply.Length > 0) _transcript.Add(new NpcDialogueTranscriptEntry(Npc.DisplayName, _view.Reply, Voice(_view.ReplyMessage)));
    }
    private string? Voice(int message) => message >= 0 && _messages != null && _messages.Entries.TryGetValue(message, out MessageText? row)
        && !string.IsNullOrWhiteSpace(row.Audio) ? row.Audio.Trim() : null;
}
