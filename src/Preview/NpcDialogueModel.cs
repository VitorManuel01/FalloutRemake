using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

namespace FalloutRemake.Preview;

public sealed record NpcDialogueOption(int Index, string Text, bool ClosesDialogue = false);

public sealed record NpcDialogueTranscriptEntry(string Speaker, string Text, string? VoiceKey = null);

public sealed record NpcDialogueNodeView(
    string NodeId,
    string ReplyText,
    string? VoiceKey,
    CameronHeadMood Mood,
    IReadOnlyList<NpcDialogueOption> Options,
    bool Closed = false);

/// <summary>
/// Decoupled UI session contract for generalized Fallout 2 NPC dialogue windows (Talking Head or classic dialogue).
/// Preview builds sessions from real <c>.msg</c> text/voice keys; audited <c>src/Runtime/</c> scripts (<c>PRL-02</c>)
/// can implement this interface directly without modifying <see cref="NpcDialogueWindow"/>.
/// </summary>
public interface INpcDialogueSession
{
    ArroyoNpcSpec Npc { get; }
    string ExamineText { get; }
    NpcDialogueNodeView Current { get; }
    IReadOnlyList<NpcDialogueTranscriptEntry> Transcript { get; }
    bool SupportsBarter { get; }
    bool Choose(int optionIndex);
    void Restart();
}

/// <summary>
/// Preview dialogue session backed by authentic Fallout 2 <c>text/&lt;lang&gt;/dialog/*.msg</c> entries and real
/// <c>{audio}</c> voice keys (e.g. Hakunin's <c>hak001..hak005</c>) without mutating runtime quest state.
/// </summary>
public sealed class PreviewNpcDialogueSession : INpcDialogueSession
{
    private sealed record NodeDef(
        string Id,
        int ReplyMsgId,
        CameronHeadMood Mood,
        (int OptionMsgId, string? NextNodeId, string? FallbackText)[] Choices,
        int? ExtraReplyMsgId = null);

    private readonly MessageTextFile? _messages;
    private readonly Dictionary<string, NodeDef> _nodes;
    private readonly string _startNodeId;
    private readonly List<NpcDialogueTranscriptEntry> _transcript = new();
    private string _currentId;
    private bool _closed;

    public ArroyoNpcSpec Npc { get; }
    public string ExamineText { get; }
    public bool SupportsBarter { get; }
    public IReadOnlyList<NpcDialogueTranscriptEntry> Transcript => _transcript;

    public PreviewNpcDialogueSession(ArroyoNpcSpec npc, MessageTextFile? messages, bool supportsBarter)
    {
        Npc = npc ?? throw new ArgumentNullException(nameof(npc));
        SupportsBarter = supportsBarter;
        _messages = messages;
        ExamineText = FirstText(messages, new[] { 150, 102, 100, 101 }, $"{npc.DisplayName} · {npc.Subtitle}");
        (_startNodeId, _nodes) = BuildGraph(npc.Role);
        _currentId = _startNodeId;
        AppendNpcTranscript(BuildNodeView(_currentId));
    }

    public NpcDialogueNodeView Current => BuildNodeView(_currentId);

    public bool Choose(int optionIndex)
    {
        if (_closed || !_nodes.TryGetValue(_currentId, out NodeDef? node)) return false;
        if (optionIndex < 0 || optionIndex >= node.Choices.Length) return false;

        var choice = node.Choices[optionIndex];
        string playerLine = ResolveText(choice.OptionMsgId, choice.FallbackText ?? "Adeus.");
        _transcript.Add(new NpcDialogueTranscriptEntry("Escolhido", playerLine));

        if (string.IsNullOrEmpty(choice.NextNodeId) || !_nodes.ContainsKey(choice.NextNodeId))
        {
            _closed = true;
            return true;
        }

        _currentId = choice.NextNodeId;
        AppendNpcTranscript(BuildNodeView(_currentId));
        return true;
    }

    public void Restart()
    {
        _transcript.Clear();
        _closed = false;
        _currentId = _startNodeId;
        AppendNpcTranscript(BuildNodeView(_currentId));
    }

    private void AppendNpcTranscript(NpcDialogueNodeView view)
    {
        if (!string.IsNullOrWhiteSpace(view.ReplyText))
            _transcript.Add(new NpcDialogueTranscriptEntry(Npc.DisplayName, view.ReplyText, view.VoiceKey));
    }

    private NpcDialogueNodeView BuildNodeView(string id)
    {
        NodeDef def = _nodes[id];
        string reply = ResolveText(def.ReplyMsgId, $"{Npc.DisplayName} observa você em silêncio.");
        if (def.ExtraReplyMsgId is int extraId)
        {
            string extra = ResolveText(extraId, "");
            if (!string.IsNullOrEmpty(extra)) reply += extra;
        }
        string? voice = ResolveVoice(def.ReplyMsgId);
        var options = new List<NpcDialogueOption>(def.Choices.Length);
        for (int i = 0; i < def.Choices.Length; i++)
        {
            var c = def.Choices[i];
            options.Add(new NpcDialogueOption(i, ResolveText(c.OptionMsgId, c.FallbackText ?? "Adeus."), string.IsNullOrEmpty(c.NextNodeId)));
        }
        return new NpcDialogueNodeView(def.Id, reply, voice, def.Mood, options, _closed);
    }

    private string ResolveText(int id, string fallback)
    {
        if (_messages != null && _messages.Entries.TryGetValue(id, out MessageText? entry) && !string.IsNullOrWhiteSpace(entry.Text))
            return entry.Text.Replace("\r\n", "\n").Trim();
        return fallback;
    }

    private string? ResolveVoice(int id)
    {
        if (_messages != null && _messages.Entries.TryGetValue(id, out MessageText? entry) && !string.IsNullOrWhiteSpace(entry.Audio))
            return entry.Audio.Trim();
        return null;
    }

    private static string FirstText(MessageTextFile? messages, int[] ids, string fallback)
    {
        if (messages != null)
        {
            foreach (int id in ids)
                if (messages.Entries.TryGetValue(id, out MessageText? entry) && !string.IsNullOrWhiteSpace(entry.Text))
                    return entry.Text.Replace("\r\n", " ").Replace("\n", " ").Trim();
        }
        return fallback;
    }

    private static (string StartId, Dictionary<string, NodeDef> Nodes) BuildGraph(ArroyoNpcRole role)
    {
        var nodes = new Dictionary<string, NodeDef>(StringComparer.Ordinal);
        void Add(NodeDef def) => nodes[def.Id] = def;

        switch (role)
        {
            case ArroyoNpcRole.Hakunin:
                // Authentic ahhakun.msg nodes with vanilla master.dat voice keys (hak001..hak005)
                Add(new("n001", 104, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (106, "n002", "Vim me despedir. Estou partindo na minha missão sagrada."),
                    (107, "n002a", "Estou saindo. Esperava que falasse normalmente desta vez."),
                    (109, "n_heal", "Estou ferido. Pode me curar?"),
                    (105, "n003", "Uh?"),
                    (108, null, "Até logo.")
                }));
                Add(new("n002", 117, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (118, "n005", "Claro. O que você precisa?"),
                    (119, "n005", "Depende... o que vai me dar?")
                }));
                Add(new("n002a", 120, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (121, "n005", "Você acabou de pedir um favor? Claro, por que não?"),
                    (122, "n005", "Faço, mas vai custar algo.")
                }));
                Add(new("n003", 123, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (124, "n004", "Uh-huh."),
                    (125, null, "Nuh-uh.")
                }));
                Add(new("n004", 126, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (127, null, "Urgh.")
                }));
                Add(new("n005", 128, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (132, "n004", "Será uma honra, sábio."),
                    (129, null, "Agora não posso, preciso começar minha missão."),
                    (131, null, "Esqueça.")
                }));
                Add(new("n_heal", 111, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (113, "n002", "Vim me despedir."),
                    (114, "n002a", "Só quero falar direito com você."),
                    (108, null, "Obrigado, até mais.")
                }));
                return ("n001", nodes);

            case ArroyoNpcRole.Mynoc:
                Add(new("n001", 152, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (154, "n_ask", "Sim, mas antes quero fazer algumas perguntas."),
                    (153, "n_go", "Sim."),
                    (155, "n_wait", "Ainda não. Vou olhar mais um pouco pela aldeia.")
                }));
                Add(new("n_ask", 158, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (159, "n_traders", "O que pode me dizer sobre os mercadores de Klamath?"),
                    (160, "n_flask", "O que sabe sobre este objeto do Vault?"),
                    (161, null, "Nada, deixe para lá.")
                }));
                Add(new("n_traders", 166, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (168, "n_flask", "E sobre o objeto do Vault sagrado?"),
                    (167, null, "Obrigado. Adeus.")
                }));
                Add(new("n_flask", 169, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (159, "n_traders", "E os mercadores de Klamath?"),
                    (171, null, "Obrigado, preciso ir.")
                }));
                Add(new("n_wait", 162, CameronHeadMood.Bad, new (int, string?, string?)[]
                {
                    (164, "n_why", "Por quê?"),
                    (163, "n_go", "Não se preocupe, tenho tudo sob controle."),
                    (165, null, "Preciso ir. Adeus.")
                }));
                Add(new("n_why", 175, CameronHeadMood.Bad, new (int, string?, string?)[]
                {
                    (154, "n_ask", "Quero fazer algumas perguntas antes de partir."),
                    (165, null, "Adeus.")
                }));
                Add(new("n_go", 156, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (157, null, "Obrigado, adeus.")
                }));
                return ("n001", nodes);

            case ArroyoNpcRole.Nagor:
                Add(new("n001", 102, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (104, "n_smoke", "Com o que você precisa de ajuda?"),
                    (103, "n_refuse", "Desculpe, não tenho tempo.")
                }));
                Add(new("n_refuse", 105, CameronHeadMood.Bad, new (int, string?, string?)[]
                {
                    (106, "n_smoke", "Espere... com o que você precisa de ajuda?"),
                    (107, null, "Faça isso então.")
                }));
                Add(new("n_smoke", 108, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (109, "n_where", "Claro. Onde ficam os campos de caça?"),
                    (110, null, "Claro. Vou procurar o Smoke agora mesmo."),
                    (111, null, "Esqueça, não tenho tempo.")
                }));
                Add(new("n_where", 112, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (113, null, "Volto com ele em breve.")
                }));
                return ("n001", nodes);

            case ArroyoNpcRole.Morlis:
                Add(new("n001", 101, CameronHeadMood.Bad, new (int, string?, string?)[]
                {
                    (104, "n_flint", "Hum, Mynoc disse..."),
                    (102, null, "Hum, certo. Desculpe.")
                }));
                Add(new("n_flint", 105, CameronHeadMood.Bad, new (int, string?, string?)[]
                {
                    (106, "n_want", "Que você talvez tenha uma pederneira (flint).")
                }));
                Add(new("n_want", 107, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (108, "n_deal", "Bem, sim.")
                }));
                Add(new("n_deal", 109, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (110, null, "Sim, senhora!")
                }));
                return ("n001", nodes);

            case ArroyoNpcRole.Jordan:
                Add(new("n001", 103, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (104, "n_train", "Claro."),
                    (105, null, "Não, obrigado.")
                }));
                Add(new("n_train", 106, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (108, null, "Obrigado, Jordan.")
                }));
                return ("n001", nodes);

            case ArroyoNpcRole.Lucas:
                Add(new("n001", 102, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (103, "n_good", "Muito bem."),
                    (104, "n_help", "Não muito bem."),
                    (106, null, "Preciso voltar à missão.")
                }));
                Add(new("n_help", 107, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (108, "n_teach", "Claro. Como pode me ajudar?"),
                    (109, null, "Não, estou indo bem.")
                }));
                Add(new("n_teach", 112, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (115, null, "Adeus.")
                }));
                Add(new("n_good", 114, CameronHeadMood.Good, new (int, string?, string?)[]
                {
                    (115, null, "Adeus.")
                }));
                return ("n001", nodes);

            case ArroyoNpcRole.Klint:
                Add(new("n001", 103, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (106, "n_block", "Preciso voltar para a aldeia."),
                    (108, null, "Certo, vou encarar o Templo.")
                }, ExtraReplyMsgId: 104));
                Add(new("n_block", 112, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (114, null, "Entendi. Vou indo então.")
                }, ExtraReplyMsgId: 113));
                return ("n001", nodes);

            default:
                Add(new("n001", 150, CameronHeadMood.Neutral, new (int, string?, string?)[]
                {
                    (-1, null, "Boa sorte na aldeia. Até logo.")
                }));
                return ("n001", nodes);
        }
    }
}
