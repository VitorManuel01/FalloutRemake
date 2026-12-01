using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>A spatial script of <c>ktsmoke.int</c> placed on a Klamath map: its hex, elevation and radius.</summary>
public sealed record KlamathTriggerSpatial(int Map, int Sid, int Tile, int Elevation, int Radius);

/// <summary>
/// KLA-001: <c>ktsmoke.int</c> (RPU, 320 bytes), a spatial script whose only procedure is
/// <code>spatial_p_proc: if (source_obj == dude_obj &amp;&amp; LVAR 0 == 0) { LVAR 0 += 1; display_msg(message_str(740, 100)); }</code>
/// The line shows once per placed spatial: LVAR 0 is the script's own local, saved with the others.
/// </summary>
internal static class KlamathTrigger
{
    internal const string Program = "scripts/ktsmoke.int";
    internal const int Size = 320, MessageList = 740, Message = 100, ShownLocal = 0;
    internal const string Sha256 = "9497B3D926279ABE8C403BD0CBA693DAF98AC88C0E2A40EEF35BADBC3FB5B84F";
}

public sealed partial class WorldSession
{
    private readonly List<string> _triggerLines = new();

    /// <summary>The <c>ktsmoke</c> spatials of the current Klamath map (pinned by size and hash; empty elsewhere).</summary>
    public IReadOnlyList<KlamathTriggerSpatial> KlamathTriggerSpatials => PrologueWorldMap.KlamathMaps.Contains(CurrentMap)
        ? ReadTriggerSpatials(CurrentMap, Current.Map) : Array.Empty<KlamathTriggerSpatial>();

    private static KlamathTriggerSpatial[] ReadTriggerSpatials(int mapId, MapDocument map)
    {
        var sids = map.ScriptBindings.Where(b => b.Program is { Path: KlamathTrigger.Program, Size: KlamathTrigger.Size, Sha256: KlamathTrigger.Sha256 })
            .Select(b => b.Sid).ToHashSet();
        return map.ActiveScripts.Where(s => sids.Contains(s.Sid) && s.Sid >> 24 == 1 && s.TypeWords.Length == 2 && (s.Flags & 2) == 0)
            .Select(s => new KlamathTriggerSpatial(mapId, s.Sid, s.TypeWords[0] & 0x3FFFFFF, (s.TypeWords[0] >> 29) & 7, s.TypeWords[1]))
            .ToArray();
    }

    /// <summary>The lines the dude's last steps triggered (the HUD log shows them).</summary>
    public string[] TakeTriggerLines()
    {
        string[] lines = _triggerLines.ToArray();
        _triggerLines.Clear();
        return lines;
    }

    /// <summary>
    /// Run the spatials on the hex the dude just walked onto (CE runs spatials after each step): <c>ktsmoke</c>'s line, and
    /// Downtown's <c>trespass</c> (<see cref="KlamathTrespass"/>). True when a line was shown.
    /// </summary>
    public bool EnterTriggerHex()
    {
        if (InCombat || OnWorldMap) return false;
        EnterTrespassHex();
        if (ScriptProfile() is not { } profile) return false;
        bool shown = false;
        foreach (KlamathTriggerSpatial spatial in KlamathTriggerSpatials)
        {
            if (spatial.Elevation != Location.Elevation || FalloutGrid.Distance(spatial.Tile, Location.Hex) > spatial.Radius) continue;
            int[] locals = (LocalBlock(CurrentMap, spatial.Sid) ?? Array.Empty<int>()).ToArray();
            if (locals.Length <= KlamathTrigger.ShownLocal || locals[KlamathTrigger.ShownLocal] != 0) continue;
            locals[KlamathTrigger.ShownLocal] += 1;
            _scriptLocals[(CurrentMap, spatial.Sid)] = locals;
            _triggerLines.Add(profile.Message(KlamathTrigger.MessageList, KlamathTrigger.Message));
            shown = true;
        }
        if (shown) TempleRevision++;
        return shown;
    }
}
