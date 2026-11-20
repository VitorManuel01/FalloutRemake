using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public enum CameronNodeId
{
    Node001,
    Node002,
    Node003,
    Node004,
    Node005,
    Node006,
    Node007,
    Node008,
    Node009,
    Node010,
    Node011,
    Node012,
    Node014,
    Node015Pass,
    Node015Fail,
    Node016,
    Node017,
    Node018,
    Node019,
    Node020,
    Node021
}

public enum CameronHeadMood
{
    Neutral,
    Good,
    Bad
}

/// <summary>
/// The Talking Head's mood in CE game_dialog: start_gdialog opens it from the speaker's reaction value (LVAR 0) through
/// reactionTranslateValue (above 10 good, above -10 neutral, else bad); each chosen option's giq_option reaction then moves
/// it one step (_gdProcessChoice → _talk_to_critter_reacts: 49 GOOD up, 51 BAD down, 50 none).
/// </summary>
public static class TalkingHeadMoodRules
{
    public const int GoodReaction = 49, NeutralReaction = 50, BadReaction = 51;
    public static CameronHeadMood Initial(int reactionValue) => reactionValue > 10 ? CameronHeadMood.Good
        : reactionValue > -10 ? CameronHeadMood.Neutral : CameronHeadMood.Bad;
    public static CameronHeadMood AfterChoice(CameronHeadMood mood, int optionReaction) => optionReaction switch
    {
        GoodReaction => mood == CameronHeadMood.Bad ? CameronHeadMood.Neutral : CameronHeadMood.Good,
        BadReaction => mood == CameronHeadMood.Good ? CameronHeadMood.Neutral : CameronHeadMood.Bad,
        _ => mood,
    };
}

public enum CameronOutcome
{
    None,
    ClosePrepared,
    StartDuel,
    AcceptSpeech,
    CloseArroyo
}

public sealed record CameronOption(int MessageId, string Text, CameronNodeId? NextNode, int Index, bool IsDone = false, bool IsSpeechBranch = false);

public sealed record CameronHistoryEntry(string Speaker, string Text, string? VoiceKey, CameronHeadMood Mood);

public sealed record CameronNodeView(
    CameronNodeId NodeId,
    string ReplyText,
    string? VoiceKey,
    CameronHeadMood Mood,
    IReadOnlyList<CameronOption> Options,
    CameronOutcome Outcome,
    SkillCheckResult? LastSpeechCheck);

public sealed record SavedCameronDialogue(
    bool Prepared = false,
    bool AskedWhy = false,
    bool AskedDeath = false,
    bool AskedUnarmed = false,
    bool ArroyoTrained = false,
    bool AskedPredecessor = false)
{
    public bool IsDefault => !Prepared && !AskedWhy && !AskedDeath && !AskedUnarmed && !ArroyoTrained && !AskedPredecessor;
}

/// <summary>
/// Complete interactive dialogue state machine for Cameron (<c>actemvil.int</c> / <c>actemvil.msg</c>)
/// across the Temple of Trials and Arroyo Village, including low-INT (<c>IN &lt;= 3</c>) and standard-INT
/// (<c>IN &gt;= 4</c>) branches, question memory (<c>LVAR_7..9</c>), preparation postponement (<c>LVAR_11</c>),
/// unarmed duel start (<c>Node009</c>), Speech skill check (<c>Node015</c>), and exact Talking Head voice
/// cues (<c>CAM1..CAM24</c>) and facial moods.
/// </summary>
public sealed class CameronDialogueSession
{
    private readonly MessageTextFile _messages;
    private readonly Func<int> _nextPercentile;
    private readonly List<CameronHistoryEntry> _history = new();

    public string PlayerName { get; }
    public int Intelligence { get; }
    public int SpeechSkill { get; }
    public int CriticalChance { get; }
    public bool SpeechTagged { get; }
    public bool InArroyoVillage { get; }
    public bool TrialAlreadyPassed { get; }
    public bool WonByDuel { get; }
    public bool WonBySpeech { get; }
    public bool LowCombatSkills { get; }

    public SavedCameronDialogue State { get; private set; }
    public CameronNodeId CurrentNode { get; private set; }
    public CameronOutcome PendingOutcome { get; private set; }
    public SkillCheckResult? LastSpeechCheck { get; private set; }
    public IReadOnlyList<CameronHistoryEntry> History => _history;

    public CameronDialogueSession(
        MessageTextFile messages,
        string playerName,
        int intelligence,
        int speechSkill,
        int criticalChance,
        bool speechTagged,
        SavedCameronDialogue? initialState = null,
        bool inArroyoVillage = false,
        bool trialAlreadyPassed = false,
        bool wonByDuel = false,
        bool wonBySpeech = false,
        bool lowCombatSkills = false,
        Func<int>? nextPercentile = null)
    {
        _messages = messages ?? throw new ArgumentNullException(nameof(messages));
        PlayerName = string.IsNullOrWhiteSpace(playerName) ? "Chosen" : playerName.Trim();
        Intelligence = intelligence;
        SpeechSkill = Math.Clamp(speechSkill, 0, 300);
        CriticalChance = Math.Clamp(criticalChance, 0, 100);
        SpeechTagged = speechTagged;
        InArroyoVillage = inArroyoVillage;
        TrialAlreadyPassed = trialAlreadyPassed;
        WonByDuel = wonByDuel;
        WonBySpeech = wonBySpeech;
        LowCombatSkills = lowCombatSkills;
        _nextPercentile = nextPercentile ?? (() => Random.Shared.Next(1, 101));

        State = initialState ?? new SavedCameronDialogue();
        CurrentNode = DetermineEntryNode();
        PendingOutcome = CameronOutcome.None;

        CameronNodeView initial = BuildView();
        _history.Add(new CameronHistoryEntry("Cameron", initial.ReplyText, initial.VoiceKey, initial.Mood));
    }

    public static CameronDialogueSession CreateForWorld(WorldSession world, MessageTextFile messages, Func<int>? nextPercentile = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var c = world.Character;
        var sheet = world.Sheet;
        bool inArroyo = world.CurrentMap == 4;
        bool wonSpeech = world.TempleProgress != null;
        bool wonDuel = world.TempleDuel == TempleDuelOutcome.Yielded;
        bool trialPassed = wonSpeech || wonDuel;
        bool lowCombat = !Enumerable.Range(0, 6).Any(c.IsTagged) && sheet.Effective.Strength < 6;

        return new CameronDialogueSession(
            messages,
            c.Name,
            sheet.Effective.Intelligence,
            sheet.Skill(CharacterSkill.Speech),
            sheet.CriticalChance,
            c.TempleSpeechTag,
            world.CameronState,
            inArroyo,
            trialPassed,
            wonDuel,
            wonSpeech,
            lowCombat,
            nextPercentile);
    }

    private CameronNodeId DetermineEntryNode()
    {
        if (InArroyoVillage)
        {
            if (LowCombatSkills && !State.ArroyoTrained)
                return CameronNodeId.Node016;
            return CameronNodeId.Node010;
        }
        return State.Prepared ? CameronNodeId.Node008 : CameronNodeId.Node001;
    }

    public CameronNodeView Current => BuildView();

    public CameronNodeView ChooseOption(int index)
    {
        CameronNodeView view = BuildView();
        if (index < 0 || index >= view.Options.Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        CameronOption chosen = view.Options[index];
        _history.Add(new CameronHistoryEntry(PlayerName, chosen.Text, null, view.Mood));

        if (chosen.IsDone)
        {
            PendingOutcome = CurrentNode switch
            {
                CameronNodeId.Node007 => CameronOutcome.ClosePrepared,
                CameronNodeId.Node009 => CameronOutcome.StartDuel,
                CameronNodeId.Node015Pass when chosen.MessageId == 171 => CameronOutcome.AcceptSpeech,
                _ => CameronOutcome.CloseArroyo
            };
            return BuildView();
        }

        // Apply LVAR transitions matching actemvil.int intermediate nodes (Node001a, Node002a/b/c, Node015a, Node019).
        if (chosen.NextNode == CameronNodeId.Node007)
            State = State with { Prepared = true };
        else if (CurrentNode == CameronNodeId.Node002)
        {
            if (chosen.NextNode == CameronNodeId.Node003) State = State with { AskedWhy = true };
            else if (chosen.NextNode == CameronNodeId.Node004) State = State with { AskedDeath = true };
            else if (chosen.NextNode == CameronNodeId.Node005) State = State with { AskedUnarmed = true };
        }
        else if (CurrentNode == CameronNodeId.Node015Pass && chosen.MessageId == 171)
        {
            PendingOutcome = CameronOutcome.AcceptSpeech;
            return BuildView();
        }
        else if (chosen.NextNode == CameronNodeId.Node019)
            State = State with { AskedPredecessor = true };
        else if (chosen.NextNode == CameronNodeId.Node017)
            State = State with { ArroyoTrained = true };

        if (CurrentNode == CameronNodeId.Node014 && chosen.MessageId == 168)
        {
            LastSpeechCheck = PercentileSkillCheck.Roll(SpeechSkill, 0, CriticalChance, criticalsEnabled: true, _nextPercentile);
            bool success = SpeechTagged && LastSpeechCheck.Outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess;
            CurrentNode = success ? CameronNodeId.Node015Pass : CameronNodeId.Node015Fail;
        }
        else if (chosen.NextNode.HasValue)
        {
            CurrentNode = chosen.NextNode.Value;
        }
        else
        {
            PendingOutcome = CameronOutcome.CloseArroyo;
            return BuildView();
        }

        CameronNodeView nextView = BuildView();
        _history.Add(new CameronHistoryEntry("Cameron", nextView.ReplyText, nextView.VoiceKey, nextView.Mood));
        return nextView;
    }

    /// <summary>
    /// Synchronizes the UI state cleanly with a forced node transition (used by rehearsal audit steps).
    /// </summary>
    public CameronNodeView ForceNode(CameronNodeId node)
    {
        CurrentNode = node;
        PendingOutcome = CameronOutcome.None;
        CameronNodeView view = BuildView();
        _history.Add(new CameronHistoryEntry("Cameron", view.ReplyText, view.VoiceKey, view.Mood));
        return view;
    }

    private CameronNodeView BuildView()
    {
        bool lowInt = Intelligence <= 3;
        (string reply, string? voice, CameronHeadMood mood) = CurrentNode switch
        {
            CameronNodeId.Node001 => (Msg(103) + PlayerName + Msg(104), Voice(7700, "CAM1"), CameronHeadMood.Neutral),
            CameronNodeId.Node002 => (Msg(111), Voice(111, "CAM2"), CameronHeadMood.Neutral),
            CameronNodeId.Node003 => (Msg(122) + PlayerName + Msg(123), Voice(7701, "CAM3"), CameronHeadMood.Neutral),
            CameronNodeId.Node004 => (Msg(126), Voice(126, "CAM4"), CameronHeadMood.Neutral),
            CameronNodeId.Node005 => (Msg(129) + PlayerName + Msg(130), Voice(7702, "CAM5"), CameronHeadMood.Neutral),
            CameronNodeId.Node006 => (Msg(133), Voice(133, "CAM6"), CameronHeadMood.Neutral),
            CameronNodeId.Node007 => (Msg(138), Voice(138, "CAM7"), CameronHeadMood.Neutral),
            CameronNodeId.Node008 => (Msg(139) + PlayerName + Msg(140), Voice(7703, "CAM8"), CameronHeadMood.Neutral),
            CameronNodeId.Node009 => (Msg(145) + PlayerName + Msg(146), Voice(7704, "CAM9"), CameronHeadMood.Good),
            CameronNodeId.Node010 => (Msg(147), Voice(147, "CAM10"), CameronHeadMood.Neutral),
            CameronNodeId.Node011 => (Msg(154), Voice(154, "CAM11"), CameronHeadMood.Neutral),
            CameronNodeId.Node012 => BuildNode012Reply(),
            CameronNodeId.Node014 => (Msg(166) + PlayerName + Msg(167), Voice(7705, "CAM15"), CameronHeadMood.Neutral),
            CameronNodeId.Node015Pass => (Msg(169), Voice(169, "CAM16"), CameronHeadMood.Good),
            CameronNodeId.Node015Fail => (Msg(170), Voice(170, "CAM17"), CameronHeadMood.Bad),
            CameronNodeId.Node016 => TrialAlreadyPassed && LowCombatSkills && !State.ArroyoTrained
                ? (Msg(302), Voice(302, "CAM19"), CameronHeadMood.Neutral)
                : (Msg(300), Voice(300, "CAM18"), CameronHeadMood.Good),
            CameronNodeId.Node017 => (Msg(307), Voice(307, "CAM20"), CameronHeadMood.Good),
            CameronNodeId.Node018 => (Msg(310), Voice(310, "CAM21"), CameronHeadMood.Neutral),
            CameronNodeId.Node019 => (Msg(401), Voice(401, "CAM22"), CameronHeadMood.Neutral),
            CameronNodeId.Node020 => (Msg(410), Voice(410, "CAM23"), CameronHeadMood.Bad),
            CameronNodeId.Node021 => (Msg(420), Voice(420, "CAM24"), CameronHeadMood.Neutral),
            _ => ("", null, CameronHeadMood.Neutral)
        };

        var options = new List<CameronOption>();
        void Add(int id, CameronNodeId? next, bool isDone = false, bool isSpeech = false) =>
            options.Add(new CameronOption(id, Msg(id), next, options.Count, isDone, isSpeech));
        void AddDone(string fallbackLabel = "[Done]") =>
            options.Add(new CameronOption(0, fallbackLabel, null, options.Count, IsDone: true));

        switch (CurrentNode)
        {
            case CameronNodeId.Node001:
                if (lowInt)
                {
                    Add(105, CameronNodeId.Node002);
                    Add(106, CameronNodeId.Node006);
                    Add(107, CameronNodeId.Node007);
                }
                else
                {
                    Add(108, CameronNodeId.Node002);
                    Add(109, CameronNodeId.Node006);
                    Add(110, CameronNodeId.Node007);
                }
                break;

            case CameronNodeId.Node002:
                if (lowInt)
                {
                    if (!State.AskedWhy) Add(112, CameronNodeId.Node003);
                    if (!State.AskedDeath) Add(113, CameronNodeId.Node004);
                    if (!State.AskedUnarmed) Add(114, CameronNodeId.Node005);
                    Add(115, CameronNodeId.Node006);
                    Add(116, CameronNodeId.Node007);
                }
                else
                {
                    if (!State.AskedWhy) Add(117, CameronNodeId.Node003);
                    if (!State.AskedDeath) Add(118, CameronNodeId.Node004);
                    if (!State.AskedUnarmed) Add(119, CameronNodeId.Node005);
                    Add(120, CameronNodeId.Node006);
                    Add(121, CameronNodeId.Node007);
                }
                break;

            case CameronNodeId.Node003:
                if (lowInt)
                {
                    Add(124, CameronNodeId.Node002);
                }
                else
                {
                    Add(125, CameronNodeId.Node002);
                    if (SpeechTagged) Add(165, CameronNodeId.Node014, isSpeech: true);
                }
                break;

            case CameronNodeId.Node004:
                Add(lowInt ? 127 : 128, CameronNodeId.Node002);
                break;

            case CameronNodeId.Node005:
                Add(lowInt ? 131 : 132, CameronNodeId.Node002);
                break;

            case CameronNodeId.Node006:
                if (lowInt)
                {
                    Add(134, CameronNodeId.Node009);
                    Add(135, CameronNodeId.Node007);
                }
                else
                {
                    Add(136, CameronNodeId.Node009);
                    Add(137, CameronNodeId.Node007);
                }
                break;

            case CameronNodeId.Node007:
            case CameronNodeId.Node009:
                AddDone();
                break;

            case CameronNodeId.Node008:
                if (lowInt)
                {
                    Add(141, CameronNodeId.Node009);
                    Add(142, CameronNodeId.Node007);
                }
                else
                {
                    Add(143, CameronNodeId.Node009);
                    Add(144, CameronNodeId.Node007);
                }
                break;

            case CameronNodeId.Node014:
                Add(168, null, isSpeech: true);
                break;

            case CameronNodeId.Node015Pass:
                Add(171, null, isDone: true, isSpeech: true);
                break;

            case CameronNodeId.Node015Fail:
                Add(172, CameronNodeId.Node002);
                break;

            case CameronNodeId.Node010:
                if (lowInt)
                {
                    Add(148, CameronNodeId.Node011);
                    Add(149, CameronNodeId.Node012);
                    Add(150, null, isDone: true);
                }
                else
                {
                    if (!State.AskedPredecessor && HasMessage(400)) Add(400, CameronNodeId.Node019);
                    Add(151, CameronNodeId.Node011);
                    Add(152, CameronNodeId.Node012);
                    Add(153, null, isDone: true);
                }
                break;

            case CameronNodeId.Node011:
                Add(lowInt ? 155 : 156, null, isDone: true);
                break;

            case CameronNodeId.Node012:
                Add(lowInt ? 158 : 159, null, isDone: true);
                break;

            case CameronNodeId.Node016:
                if (LowCombatSkills && !State.ArroyoTrained)
                {
                    if (lowInt)
                    {
                        Add(303, CameronNodeId.Node017);
                        Add(304, CameronNodeId.Node018);
                    }
                    else
                    {
                        Add(305, CameronNodeId.Node017);
                        Add(306, CameronNodeId.Node018);
                    }
                }
                else
                {
                    Add(301, null, isDone: true);
                }
                break;

            case CameronNodeId.Node017:
                Add(lowInt ? 308 : 309, null, isDone: true);
                break;

            case CameronNodeId.Node018:
                Add(lowInt ? 311 : 312, null, isDone: true);
                break;

            case CameronNodeId.Node019:
                Add(402, null, isDone: true);
                Add(403, CameronNodeId.Node020);
                break;

            case CameronNodeId.Node020:
                Add(411, null, isDone: true);
                Add(412, CameronNodeId.Node021);
                break;

            case CameronNodeId.Node021:
                Add(421, null, isDone: true);
                break;
        }

        return new CameronNodeView(CurrentNode, reply, voice, mood, options, PendingOutcome, LastSpeechCheck);
    }

    private (string, string?, CameronHeadMood) BuildNode012Reply()
    {
        if (WonByDuel) return (Msg(157), Voice(157, "CAM12"), CameronHeadMood.Good);
        if (WonBySpeech) return (Msg(201), Voice(201, "CAM13"), CameronHeadMood.Good);
        return (Msg(200), Voice(200, "CAM14"), CameronHeadMood.Neutral);
    }

    private string Msg(int id) =>
        _messages.Entries.TryGetValue(id, out MessageText? entry)
            ? entry.Text
            : $"#{id}";

    private bool HasMessage(int id) => _messages.Entries.ContainsKey(id);

    private string Voice(int id, string fallback) =>
        _messages.Entries.TryGetValue(id, out MessageText? entry) && !string.IsNullOrWhiteSpace(entry.Audio)
            ? entry.Audio.Trim()
            : fallback;
}
