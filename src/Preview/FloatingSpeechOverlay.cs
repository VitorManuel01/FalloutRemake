using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Authentic Fallout 2 / RPU overhead floating captions (<c>float_msg</c>, opcode <c>0x810A</c>) anchored above the
/// speaking actor's 3D head. Only emits captions when original RPU scripts actually invoke <c>float_msg</c>:
/// <list type="bullet">
/// <item><c>talk_p_proc</c> floats via <see cref="IntDialogueMachine"/> (<c>acnagor</c>, <c>acmorlis</c>, <c>acfist</c>, <c>ahelder</c>, <c>ahhakun</c>, <c>acmynoc</c>, Klamath NPCs)</item>
/// <item><c>aceric.int</c> (Feargus) float-only well remarks (<c>Node001</c> 101..103 / <c>Node002</c> 104..106)</item>
/// <item><c>acjordan.int</c> (<c>Node001</c> 102), <c>acvillgr.int</c> / <c>acwarior.int</c> hostile <c>Node009</c></item>
/// <item><c>acdog.int</c> (Smoke) join bark (<c>generic.msg</c> 905: "Woof! Woof!")</item>
/// <item><c>actemvil.int</c> (Cameron) Temple duel yield (161) and hostile attack (160)</item>
/// <item><c>acmynoc.int</c> (Mynoc) bridge approach reminder (500, when <c>GVAR 531 == 0</c>)</item>
/// <item><c>ahhakun.int</c> (Hakunin) chest theft warnings (<c>MVAR 0</c> = 1/3 -> 300, 5 -> 301)</item>
/// </list>
/// </summary>
public partial class TemplePreview
{
    private const float FloatSpeechMaxWidth = 280f;
    private const int FloatSpeechFontSize = 14;
    private static readonly Regex WhitespaceCollapse = new(@"\s+", RegexOptions.Compiled);

    private Control? _floatingSpeechLayer;
    private readonly Dictionary<string, FloatingSpeechEntry> _floatingSpeech = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MessageTextFile?> _floatMsgFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _floatSpeechRng = new();
    private bool _feargusFixedThanked;
    private bool _mynocBridgeFloatShown;
    private int _hakuninWarnedStage;
    private double _approachFloatCooldown;

    private sealed class FloatingSpeechEntry
    {
        public required string ActorKey { get; init; }
        public required Label Label { get; init; }
        public required Vector2 BoxSize { get; init; }
        public required double TotalDuration { get; init; }
        public double Remaining { get; set; }
    }

    private void EnsureFloatingSpeechLayer()
    {
        if (_floatingSpeechLayer != null && GodotObject.IsInstanceValid(_floatingSpeechLayer)) return;
        _floatingSpeechLayer = new Control
        {
            Name = "FloatingSpeechLayer",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 4
        };
        _hud.AddChild(_floatingSpeechLayer);
        _floatingSpeechLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // Keep floating captions behind modal windows and below inspection HUD overlays.
        _hud.MoveChild(_floatingSpeechLayer, 0);
    }

    private void ClearFloatingSpeech()
    {
        foreach (FloatingSpeechEntry entry in _floatingSpeech.Values)
            if (GodotObject.IsInstanceValid(entry.Label)) entry.Label.QueueFree();
        _floatingSpeech.Clear();
        _mynocBridgeFloatShown = false;
        _hakuninWarnedStage = 0;
        _approachFloatCooldown = 0.25;
    }

    /// <summary>
    /// Displays an authentic Fallout 2 overhead floating speech caption (<c>float_msg</c>) with balanced
    /// multi-line wrapping (never collapsing to 1-2 words per line) anchored directly above the speaker's 3D head.
    /// </summary>
    private void ShowFloatingSpeech(string actorKey, string text, int fo2ColorCode = 8) =>
        ShowFloatingSpeech(actorKey, text, FalloutFloatColor(fo2ColorCode));

    /// <summary>color.pal, for the combat taunts' palette colors (ai.txt color).</summary>
    private byte[]? _combatPalette;

    // _ai_print_msg: a taunt floats only while no other floating text shows (textObjectsGetCount() == 0), in its packet's
    // palette color (CE leaves an unmapped entry black; six bits widened by << 2).
    private void ShowCombatTaunt(CombatantTaunted taunt)
    {
        if (_floatingSpeech.Count > 0) return;
        Color color = FalloutFloatColor(8);
        if (_combatPalette is { } pal && taunt.Color is >= 0 and < 256 && pal.Length >= 768)
        {
            int p = taunt.Color * 3;
            color = pal[p] <= 63 && pal[p + 1] <= 63 && pal[p + 2] <= 63
                ? Color.Color8((byte)(pal[p] << 2), (byte)(pal[p + 1] << 2), (byte)(pal[p + 2] << 2)) : Colors.Black;
        }
        ShowFloatingSpeech(taunt.CombatantId, taunt.Text, color);
    }

    private void ShowFloatingSpeech(string actorKey, string text, Color textColor)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(actorKey)) return;
        string cleaned = WhitespaceCollapse.Replace(text.Trim(), " ");
        if (cleaned.Length == 0) return;

        EnsureFloatingSpeechLayer();
        if (_floatingSpeechLayer == null) return;

        if (_floatingSpeech.TryGetValue(actorKey, out FloatingSpeechEntry? existing))
        {
            if (GodotObject.IsInstanceValid(existing.Label)) existing.Label.QueueFree();
            _floatingSpeech.Remove(actorKey);
        }

        var label = new Label
        {
            Name = "FloatSpeech_" + actorKey,
            Text = cleaned,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        label.AddThemeFontSizeOverride("font_size", FloatSpeechFontSize);
        label.AddThemeColorOverride("font_color", textColor);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 4);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.85f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 2);

        _floatingSpeechLayer.AddChild(label);

        // Measure true unwrapped width via Font (Label.GetCombinedMinimumSize returns X=1px when AutowrapMode != Off!).
        Font font = label.GetThemeFont("font");
        Vector2 singleLine = font.GetStringSize(cleaned, HorizontalAlignment.Left, -1, FloatSpeechFontSize);
        float boxWidth;
        if (singleLine.X + 18f <= FloatSpeechMaxWidth)
        {
            // Keep short lines cleanly on a single line without wrapping.
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            boxWidth = Math.Max(48f, Mathf.Ceil(singleLine.X) + 18f);
        }
        else
        {
            // Balance line lengths across N lines so we never get awkward 1-word orphan tails.
            int targetLines = (int)Math.Ceiling(singleLine.X / (FloatSpeechMaxWidth - 18f));
            float balanced = (singleLine.X / Math.Max(1, targetLines)) + 34f;
            boxWidth = Math.Clamp(Mathf.Ceil(balanced), 164f, FloatSpeechMaxWidth);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }

        Vector2 multiSize = font.GetMultilineStringSize(
            cleaned,
            HorizontalAlignment.Center,
            label.AutowrapMode == TextServer.AutowrapMode.Off ? -1f : boxWidth - 8f,
            FloatSpeechFontSize);
        float boxHeight = Math.Max(22f, Mathf.Ceil(multiSize.Y) + 10f);
        var boxSize = new Vector2(boxWidth, boxHeight);
        label.CustomMinimumSize = boxSize;
        label.Size = boxSize;

        double duration = Math.Clamp(2.8 + cleaned.Length * 0.055, 3.4, 7.6);
        _floatingSpeech[actorKey] = new FloatingSpeechEntry
        {
            ActorKey = actorKey,
            Label = label,
            BoxSize = boxSize,
            TotalDuration = duration,
            Remaining = duration
        };
        PositionFloatingSpeechLabels();
    }

    private void ShowScriptFloats(ScriptTalkView view, string fallbackNpcKey)
    {
        if (view.Floats.Length > 0)
        {
            foreach (IntFloatEvent fl in view.Floats)
            {
                string key = fl.Who == IntObjectKind.Dude ? "player" : (view.SpeakerKey ?? fallbackNpcKey);
                ShowFloatingSpeech(key, fl.Text, fl.Color);
            }
            return;
        }
        // Fallback for scripts whose talk_p_proc only produced float lines without opening a dialog.
        if (!view.Open && view.Lines.Length > 0 && string.IsNullOrEmpty(view.Reply))
            ShowFloatingSpeech(view.SpeakerKey ?? fallbackNpcKey, view.Lines[^1], 8);
    }

    /// <summary>
    /// Authentic RPU <c>aceric.int</c> (Feargus) <c>talk_p_proc</c>: never opens a dialog modal; floats well lines.
    /// Broken well (<c>MVAR 4 == 0</c>) -> 101..103; fixed well -> 104 first time, then 104..106.
    /// </summary>
    private bool TryFloatFeargusTalk(PreviewObject npc)
    {
        if (_campaign == null || _campaign.CurrentMap != 4) return false;
        string norm = ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(npc.Source));
        if (norm != "aceric") return false;

        bool wellFixed = _campaign.WellRepaired
            || _campaign.ScriptVariable(IntVariableScope.Map, ArroyoQuestProfile.WellMapVariable, 4) != 0;
        int id;
        if (!wellFixed)
            id = _floatSpeechRng.Next(101, 104);
        else if (!_feargusFixedThanked)
        {
            _feargusFixedThanked = true;
            id = 104;
        }
        else
            id = _floatSpeechRng.Next(104, 107);

        string line = ReadDialogMessage("aceric.msg", id)
            ?? (wellFixed ? "Hey, thanks for fixing the well!" : "Wahh!!! Please fix the well.");
        ShowFloatingSpeech(npc.Source.Key, line, 8);
        _hud.Modular.AppendLog("dialogue", $"Feargus: \"{line}\"", repeat: true);
        return true;
    }

    /// <summary>
    /// Authentic RPU <c>acvillgr.int</c> / <c>acwarior.int</c> hostile <c>Node009</c> float when Arroyo is hostile
    /// (<c>GVAR 7 == 1</c>) or the NPC was wronged/caught stealing.
    /// </summary>
    private bool TryFloatHostileArroyoTalk(PreviewObject npc)
    {
        if (_campaign == null || _campaign.CurrentMap is not (4 or 5)) return false;
        string norm = ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(npc.Source));
        if (norm is not ("acvillgr" or "acwarior")) return false;

        bool villageHostile = _campaign.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal) == 1;
        bool personalHostile = npc.Source.Header.Sid != -1
            && (_campaign.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, _campaign.CurrentMap, npc.Source.Header.Sid) == ArroyoHostilityProfile.Caught
                || _campaign.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.WrongedVariable, _campaign.CurrentMap, npc.Source.Header.Sid) == 1);
        if (!villageHostile && !personalHostile) return false;

        int[] ids = norm == "acvillgr" ? new[] { 176, 177, 180, 181, 182 } : new[] { 176, 177, 178, 179 };
        int id = ids[_floatSpeechRng.Next(ids.Length)];
        string msgFile = norm + ".msg";
        string line = ReadDialogMessage(msgFile, id) ?? (norm == "acvillgr" ? "You are evil. The Chosen One is evil!" : "You betray us. You must die.");
        string speaker = ResolveArroyoNpc(npc)?.DisplayName ?? (norm == "acvillgr" ? "Aldeão" : "Guerreiro");
        ShowFloatingSpeech(npc.Source.Key, line, 8);
        _hud.Modular.AppendLog("dialogue", $"{speaker}: \"{line}\"", repeat: true);
        return true;
    }

    /// <summary>
    /// Authentic RPU <c>actemvil.int</c> (Cameron) floating lines:
    /// <list type="bullet">
    /// <item>160 (<c>Node013</c>, hostile attack): "Chosen One, my ass. I am going to make you the dead one!"</item>
    /// <item>161 (<c>combat_p_proc</c>, Temple sparring yield): "You have defeated me. You are worthy, Chosen One."</item>
    /// </list>
    /// </summary>
    private void ShowCameronFloat(int messageId, string? actorKey = null)
    {
        string line = CameronLine(messageId);
        if (string.IsNullOrWhiteSpace(line)) return;
        string? key = actorKey ?? _layout?.Objects.FirstOrDefault(o =>
            o.Kind == PreviewKind.Critter
            && (o.Source.Header.Pid == CameronPid || ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == "actemvil"))?.Source.Key;
        if (!string.IsNullOrWhiteSpace(key))
            ShowFloatingSpeech(key, line, 8);
    }

    /// <summary>
    /// Authentic RPU <c>critter_p_proc</c> proximity/sight floating captions in Arroyo:
    /// <list type="bullet">
    /// <item>Map 5 (<c>arbridge</c>) Mynoc (<c>acmynoc.int</c>): when <c>GVAR 531 == 0</c>, visible on screen and sees dude -> floats msg 500 ("Have you talked to the Elder yet?").</item>
    /// <item>Map 4 (<c>arvillag</c>) Hakunin (<c>ahhakun.int</c>): when Hakunin sees dude and <c>MVAR 0</c> is 1/3 -> floats msg 300; when 5 -> floats msg 301.</item>
    /// </list>
    /// </summary>
    private void StepArroyoApproachFloats()
    {
        if (_test || _checkingNavigation || InCombat || InspectorOpen || _campaign == null || _layout == null || _camera == null)
            return;

        // 1) Mynoc on Arroyo Bridge (Map 5): acmynoc.int critter_p_proc @3282
        if (_campaign.CurrentMap == 5 && !_mynocBridgeFloatShown
            && _campaign.ScriptVariable(IntVariableScope.GameGlobal, ArroyoElderQuestProfile.TalkedToElderGlobal) == 0
            && _campaign.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal) == 0)
        {
            PreviewObject? mynoc = _layout.Objects.FirstOrDefault(o =>
                o.Kind == PreviewKind.Critter && o.Source.Header.Elevation == _elevation
                && !_campaign.IsDefeated(5, o.Source.Key)
                && (o.Source.Header.Pid == ArroyoNpcCatalog.MynocPid || ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == "acmynoc"));
            if (mynoc != null && IsCritterVisibleOnScreen(mynoc.Source.Key) && CritterCanSeePlayer(mynoc.Source))
            {
                _mynocBridgeFloatShown = true;
                string line = ReadDialogMessage("acmynoc.msg", 500) ?? "Have you talked to the Elder yet?";
                ShowFloatingSpeech(mynoc.Source.Key, line, 8);
                _hud.Modular.AppendLog("dialogue", $"Mynoc: \"{line}\"", repeat: true);
            }
        }

        // 2) Hakunin in Arroyo Village (Map 4): ahhakun.int critter_p_proc @5062/@5132/@5202 (chest theft warnings)
        if (_campaign.CurrentMap == 4)
        {
            int theftStage = _campaign.ScriptVariable(IntVariableScope.Map, 0, 4);
            if (theftStage is 1 or 3 or 5 && theftStage > _hakuninWarnedStage)
            {
                PreviewObject? hakunin = _layout.Objects.FirstOrDefault(o =>
                    o.Kind == PreviewKind.Critter && o.Source.Header.Elevation == _elevation
                    && !_campaign.IsDefeated(4, o.Source.Key)
                    && (o.Source.Header.Pid == ArroyoNpcCatalog.HakuninPid || ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == "ahhakun"));
                if (hakunin != null && CritterCanSeePlayer(hakunin.Source))
                {
                    _hakuninWarnedStage = theftStage;
                    int msgId = theftStage == 5 ? 301 : 300;
                    string line = ReadDialogMessage("ahhakun.msg", msgId)
                        ?? (msgId == 301
                            ? "You must now pay for your sins, Chosen One."
                            : "Those who steal carry a great burden. Remember this, Chosen One.");
                    ShowFloatingSpeech(hakunin.Source.Key, line, 8);
                    _hud.Modular.AppendLog("dialogue", $"Hakunin: \"{line}\"", repeat: true);
                }
            }
        }
    }

    private bool IsCritterVisibleOnScreen(string actorKey)
    {
        if (!TryGetActorHeadWorldPosition(actorKey, out Vector3 head) || _camera == null || _camera.IsPositionBehind(head))
            return false;
        Rect2 vp = GetViewport().GetVisibleRect();
        return vp.Grow(-16f).HasPoint(_camera.UnprojectPosition(head));
    }

    private bool CritterCanSeePlayer(MapObject critter)
    {
        if (_campaign == null || _navigation == null) return false;
        Prototype? proto = _campaign.Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid);
        int perception = proto != null ? CritterSight.Perception(CritterPrototypeData.Read(proto)) : 5;
        return CritterSight.Sees(critter, perception, _campaign.Location.Hex, _navigation, _campaign.Sneak);
    }

    private string? ReadDialogMessage(string msgFile, int id)
    {
        if (!_floatMsgFiles.TryGetValue(msgFile, out MessageTextFile? file))
        {
            file = null;
            try
            {
                if (_directory != null)
                {
                    var sources = GetTalkingHeadSources();
                    string lang = _objectText?.Language ?? "english";
                    sources.TryReadMessageText(lang, msgFile, out file);
                }
            }
            catch (Exception)
            {
                file = null;
            }
            _floatMsgFiles[msgFile] = file;
        }
        return file != null && file.Entries.TryGetValue(id, out MessageText? entry) && !string.IsNullOrWhiteSpace(entry.Text)
            ? WhitespaceCollapse.Replace(entry.Text.Trim(), " ")
            : null;
    }

    private void UpdateFloatingSpeech(double delta)
    {
        if (_floatingSpeech.Count > 0)
        {
            if (!InspectorOpen)
            {
                var expired = new List<string>();
                foreach (var (key, entry) in _floatingSpeech)
                {
                    entry.Remaining -= delta;
                    if (entry.Remaining <= 0.0 || !GodotObject.IsInstanceValid(entry.Label))
                    {
                        if (GodotObject.IsInstanceValid(entry.Label)) entry.Label.QueueFree();
                        expired.Add(key);
                        continue;
                    }
                    float alpha = entry.Remaining < 0.35 ? (float)(entry.Remaining / 0.35) : 1f;
                    entry.Label.Modulate = new Color(1f, 1f, 1f, Math.Clamp(alpha, 0f, 1f));
                }
                foreach (string key in expired) _floatingSpeech.Remove(key);
            }
            PositionFloatingSpeechLabels();
        }

        if (!_test && !_checkingNavigation && !InCombat && !InspectorOpen)
        {
            _approachFloatCooldown -= delta;
            if (_approachFloatCooldown <= 0.0)
            {
                _approachFloatCooldown = 0.5;
                StepArroyoApproachFloats();
            }
        }
    }

    private void PositionFloatingSpeechLabels()
    {
        if (_floatingSpeech.Count == 0 || _camera == null || !GodotObject.IsInstanceValid(_camera)) return;
        Rect2 viewport = GetViewport().GetVisibleRect();
        float hudLimitY = viewport.Size.Y - _hud.Modular.PanelHeight - 10f;
        var placed = new List<Rect2>(_floatingSpeech.Count);

        foreach (FloatingSpeechEntry entry in _floatingSpeech.Values)
        {
            if (!GodotObject.IsInstanceValid(entry.Label)) continue;
            if (InspectorOpen || !TryGetActorHeadWorldPosition(entry.ActorKey, out Vector3 worldHead) || _camera.IsPositionBehind(worldHead))
            {
                entry.Label.Visible = false;
                continue;
            }

            Vector2 screen = _camera.UnprojectPosition(worldHead);
            if (screen.X < -80f || screen.X > viewport.Size.X + 80f || screen.Y < -40f || screen.Y > viewport.Size.Y + 40f)
            {
                entry.Label.Visible = false;
                continue;
            }

            float w = entry.BoxSize.X;
            float h = entry.BoxSize.Y;
            entry.Label.Size = entry.BoxSize;

            float x = Math.Clamp(screen.X - w * 0.5f, 10f, Math.Max(10f, viewport.Size.X - w - 10f));
            float y = Math.Clamp(screen.Y - h - 8f, 10f, Math.Max(10f, hudLimitY - h));
            var rect = new Rect2(x, y, w, h);

            // Prevent overlapping bubbles when two nearby NPCs speak simultaneously.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                bool collided = false;
                foreach (Rect2 other in placed)
                {
                    if (rect.Intersects(other.Grow(4f)))
                    {
                        rect.Position = new Vector2(rect.Position.X, Math.Max(10f, other.Position.Y - h - 6f));
                        collided = true;
                    }
                }
                if (!collided) break;
            }

            entry.Label.Position = rect.Position;
            entry.Label.Visible = true;
            placed.Add(rect);
        }
    }

    private bool TryGetActorHeadWorldPosition(string actorKey, out Vector3 worldHead)
    {
        worldHead = Vector3.Zero;
        if (actorKey == "player")
        {
            if (_walkerNode == null || !GodotObject.IsInstanceValid(_walkerNode)) return false;
            worldHead = _walkerNode.Position + new Vector3(0f, 2.10f, 0f);
            return true;
        }
        float headY = 2.05f;
        if (_layout?.Objects.FirstOrDefault(o => o.Source.Key == actorKey) is { } obj)
        {
            if (obj.Source.Header.Elevation != _elevation) return false;
            headY = obj.Source.Header.Pid switch
            {
                0x01000009 or 0x01000050 or 0x01000051 or 0x01000053 or 0x01000056 or 0x0100017E or 0x01000005 => 1.25f, // dog/gecko/ant/radscorpion
                0x0100000A => 1.95f, // brahmin
                // KLA-001: the Klamath creatures, robots and children float just above their model's height.
                int pid when KlamathCreatureCatalog.For(pid) is { } klamath => klamath.Height + .3f,
                _ => 2.08f
            };
        }
        if (_creatureModels.TryGetValue(actorKey, out var rig) && GodotObject.IsInstanceValid(rig.Node) && rig.Node.IsVisibleInTree())
        {
            worldHead = new Vector3(rig.Node.GlobalPosition.X, rig.Node.GlobalPosition.Y + headY, rig.Node.GlobalPosition.Z);
            return true;
        }
        if (_bodies.TryGetValue(actorKey, out StaticBody3D? body) && GodotObject.IsInstanceValid(body) && body.IsVisibleInTree())
        {
            worldHead = new Vector3(body.GlobalPosition.X, body.GlobalPosition.Y - 0.45f + headY, body.GlobalPosition.Z);
            return true;
        }
        return false;
    }

    /// <summary>Classic Fallout 2 <c>FLOAT_MSG_*</c> palette codes.</summary>
    private static Color FalloutFloatColor(int code) => code switch
    {
        2 => new Color("f45c50"), // FLOAT_MSG_RED
        3 => new Color("66e85c"), // FLOAT_MSG_GREEN
        4 => new Color("68a8f8"), // FLOAT_MSG_BLUE
        5 => new Color("d48cf8"), // FLOAT_MSG_PURPLE
        6 => new Color("8e9498"), // FLOAT_MSG_NEAR_WHITE / grey
        7 => new Color("f08a66"), // FLOAT_MSG_LIGHT_RED
        9 => new Color("f6f6ec"), // FLOAT_MSG_WHITE
        10 => new Color("b0b6b0"), // FLOAT_MSG_GREY
        11 => new Color("909690"), // FLOAT_MSG_DARK_GREY
        12 => new Color("d6d8ce"), // FLOAT_MSG_LIGHT_GREY
        _ => new Color("f8f078") // FLOAT_MSG_YELLOW / NORMAL (0, 8)
    };
}
