using System;
using System.Collections.Generic;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// PRL-02 seed of the multi-NPC dialogue engine: the classic reply-and-options window for NPCs without Talking Head art.
/// It only shows a node (speaker, reply, numbered options) and reports the chosen index; the world decides what happens.
/// </summary>
public partial class ClassicDialogueWindow : AcceptDialog
{
    private readonly Label _speaker = new() { Name = "DialogueSpeaker" };
    private readonly RichTextLabel _reply = new() { Name = "DialogueReply", BbcodeEnabled = false, FitContent = true, ScrollActive = false };
    private readonly VBoxContainer _options = new() { Name = "DialogueOptions" };
    private readonly Button _barter = new() { Name = "DialogueBarter", Text = "BARTER", Visible = false };
    public event Action<int>? OptionChosen;
    public Action? BarterRequested { get; set; }
    public void SetBarterAvailable(bool available) => _barter.Visible = available;
    public IReadOnlyList<string> Options => _optionTexts;
    public string ReplyText => _reply.Text;
    private readonly List<string> _optionTexts = new();

    public ClassicDialogueWindow()
    {
        Name = "ClassicDialogueWindow"; Exclusive = true; Transient = true; Unresizable = true;
        var layout = new VBoxContainer { Name = "DialogueLayout", CustomMinimumSize = new(560, 220) };
        layout.AddThemeConstantOverride("separation", 10);
        _speaker.AddThemeFontSizeOverride("font_size", 16);
        _reply.CustomMinimumSize = new(540, 80);
        layout.AddChild(_speaker); layout.AddChild(_reply); layout.AddChild(new HSeparator()); layout.AddChild(_options);
        _barter.Pressed += () => BarterRequested?.Invoke();
        layout.AddChild(_barter);
        AddChild(layout);
        GetOkButton().Hide();
    }

    public void ShowNode(string speaker, string reply, IReadOnlyList<string> options)
    {
        _speaker.Text = speaker; _reply.Text = reply; _optionTexts.Clear(); _optionTexts.AddRange(options);
        foreach (Node child in _options.GetChildren()) { _options.RemoveChild(child); child.QueueFree(); }
        for (int i = 0; i < options.Count; i++)
        {
            int index = i;
            var button = new Button { Name = $"DialogueOption{i}", Text = $"{i + 1}. {options[i]}", Alignment = HorizontalAlignment.Left, Flat = true };
            button.Pressed += () => OptionChosen?.Invoke(index);
            _options.AddChild(button);
        }
    }

    public void Choose(int index) { if (index >= 0 && index < _optionTexts.Count) OptionChosen?.Invoke(index); }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false } key && key.Keycode is >= Key.Key1 and <= Key.Key9)
        {
            int index = (int)(key.Keycode - Key.Key1);
            if (index < _optionTexts.Count) { GetViewport().SetInputAsHandled(); Choose(index); }
        }
    }
}
