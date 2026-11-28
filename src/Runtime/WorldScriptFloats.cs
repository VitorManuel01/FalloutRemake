using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Runtime;

/// <summary>A <c>float_msg</c> a script ran outside a talk: who floated it (the critter's key, or <c>player</c>), the
/// text and the Fallout 2 color code.</summary>
public sealed record ScriptFloat(string Speaker, string Text, int Color);

public sealed partial class WorldSession
{
    /// <summary>The presentation draws these and takes them; headless runs never take them, so the queue keeps only the
    /// newest floats.</summary>
    private const int ScriptFloatLimit = 32;
    private readonly List<ScriptFloat> _scriptFloats = new();

    /// <summary>Balloons the scripts floated on their own since the last call (townsfolk remarks, Smiley at the cave exit).
    /// The same text also goes to the HUD log through the line queues.</summary>
    public ScriptFloat[] TakeScriptFloats()
    {
        var floats = _scriptFloats.ToArray();
        _scriptFloats.Clear();
        return floats;
    }

    private void QueueScriptFloats(string npcKey, IEnumerable<IntFloatEvent> floats)
    {
        foreach (IntFloatEvent f in floats.Where(f => !string.IsNullOrWhiteSpace(f.Text)))
            _scriptFloats.Add(new(f.Who == IntObjectKind.Dude ? "player" : npcKey, f.Text, f.Color));
        if (_scriptFloats.Count > ScriptFloatLimit) _scriptFloats.RemoveRange(0, _scriptFloats.Count - ScriptFloatLimit);
    }
}
