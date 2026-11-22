using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private Control? _floatingSpeechLayer;
    private readonly Dictionary<string, FloatingSpeechEntry> _floatingSpeech = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _ambientMsgCache = new(StringComparer.OrdinalIgnoreCase);
    private double _ambientSpeechTimer = 3.5;
    private readonly Random _ambientSpeechRng = new();

    private sealed class FloatingSpeechEntry
    {
        public required string ActorKey { get; init; }
        public required Label Label { get; init; }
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
    }

    /// <summary>
    /// Displays an authentic Fallout 2 overhead floating speech caption (<c>float_msg</c>)
    /// anchored directly above the speaking NPC's (or player's) 3D head.
    /// </summary>
    private void ShowFloatingSpeech(string actorKey, string text, int fo2ColorCode = 8)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(actorKey)) return;
        string cleaned = text.Trim().Replace("\r\n", " ").Replace('\n', ' ');
        if (cleaned.Length == 0) return;

        EnsureFloatingSpeechLayer();
        if (_floatingSpeechLayer == null) return;

        if (_floatingSpeech.TryGetValue(actorKey, out FloatingSpeechEntry? existing))
        {
            if (GodotObject.IsInstanceValid(existing.Label)) existing.Label.QueueFree();
            _floatingSpeech.Remove(actorKey);
        }

        Color textColor = FalloutFloatColor(fo2ColorCode);
        var label = new Label
        {
            Name = "FloatSpeech_" + actorKey,
            Text = cleaned,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(0, 0),
            Size = new Vector2(236, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        label.AddThemeFontSizeOverride("font_size", 14);
        label.AddThemeColorOverride("font_color", textColor);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 4);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.85f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 2);

        _floatingSpeechLayer.AddChild(label);
        double duration = Math.Clamp(2.6 + cleaned.Length * 0.055, 3.2, 7.2);
        _floatingSpeech[actorKey] = new FloatingSpeechEntry
        {
            ActorKey = actorKey,
            Label = label,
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

    private void UpdateFloatingSpeech(double delta)
    {
        if (_floatingSpeech.Count == 0)
        {
            AdvanceAmbientNpcSpeech(delta);
            return;
        }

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
        AdvanceAmbientNpcSpeech(delta);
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

            // Compute tight wrapped box width/height (FO2 float width capped at ~236 px).
            entry.Label.ResetSize();
            Vector2 natural = entry.Label.GetCombinedMinimumSize();
            float w = Math.Clamp(natural.X + 6f, 48f, 236f);
            entry.Label.Size = new Vector2(w, 0f);
            Vector2 wrapped = entry.Label.GetCombinedMinimumSize();
            float h = Math.Max(20f, wrapped.Y);
            entry.Label.Size = new Vector2(w, h);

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

    private void AdvanceAmbientNpcSpeech(double delta)
    {
        if (_test || _checkingNavigation || InCombat || InspectorOpen || _campaign == null || _layout == null || _directory == null)
            return;

        _ambientSpeechTimer -= delta;
        if (_ambientSpeechTimer > 0.0) return;
        _ambientSpeechTimer = 5.5 + _ambientSpeechRng.NextDouble() * 4.0;

        // Pick a living non-hostile visible NPC on screen with authentic FO2 ambient lines.
        Rect2 vp = GetViewport().GetVisibleRect();
        var candidates = new List<(PreviewObject Obj, string MsgFile, int MinId, int MaxId)>();
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Critter || obj.Source.Header.Elevation != _elevation) continue;
            if (_campaign.IsDefeated(_campaign.CurrentMap, obj.Source.Key)) continue;
            if ((obj.Source.Header.Flags & HexNavigation.Hidden) != 0) continue;
            if (_campaign.IsEnemyHighlightTarget(_campaign.CurrentMap, obj.Source)) continue;
            if (_floatingSpeech.ContainsKey(obj.Source.Key)) continue;
            if (!TryGetActorHeadWorldPosition(obj.Source.Key, out Vector3 head) || _camera.IsPositionBehind(head)) continue;
            Vector2 pt = _camera.UnprojectPosition(head);
            if (!vp.Grow(-48f).HasPoint(pt)) continue;

            if (obj.Source.Header.Pid == 0x0100000A) // Brahmin -> acbrahmn.msg (201..205: "Moo." / "Moo, I say.")
            {
                candidates.Add((obj, "acbrahmn.msg", 201, 205));
                continue;
            }
            if (obj.Source.Header.Pid == 0x01000009) // Dog (Smoke)
            {
                candidates.Add((obj, "acdog.msg", 900, 910));
                continue;
            }
            if (ResolveArroyoNpc(obj) is { } spec && spec.Role is ArroyoNpcRole.Villager or ArroyoNpcRole.Warrior)
            {
                candidates.Add((obj, spec.DialogMsgFile, 150, 158));
                continue;
            }
            if (_campaign.CurrentMap is 9 or 10 or 11 or 12 or 13 or 14) // Klamath maps
            {
                string? script = ScriptNameFor(obj.Source);
                string norm = ArroyoNpcCatalog.NormalizeScript(script);
                if (norm is "kccitzn" or "kctrapr" or "kcgnratr" or "kcdunton")
                    candidates.Add((obj, norm + ".msg", 150, 175));
            }
        }
        if (candidates.Count == 0) return;

        var chosen = candidates[_ambientSpeechRng.Next(candidates.Count)];
        string[] lines = LoadAmbientLines(chosen.MsgFile, chosen.MinId, chosen.MaxId);
        if (lines.Length == 0) return;
        ShowFloatingSpeech(chosen.Obj.Source.Key, lines[_ambientSpeechRng.Next(lines.Length)], 8);
    }

    private string[] LoadAmbientLines(string msgFile, int minId, int maxId)
    {
        string cacheKey = $"{msgFile}:{minId}:{maxId}";
        if (_ambientMsgCache.TryGetValue(cacheKey, out string[]? cached)) return cached;
        var found = new List<string>();
        try
        {
            if (_directory != null)
            {
                var sources = new TalkingHeadModSources(new GameData(_directory));
                string lang = _objectText?.Language ?? "english";
                if (sources.TryReadMessageText(lang, msgFile, out MessageTextFile? file) && file != null)
                {
                    foreach (var (id, entry) in file.Entries)
                    {
                        if (id < minId || id > maxId) continue;
                        string t = entry.Text.Trim();
                        if (t.Length < 3 || t.Length > 90) continue;
                        if (t.StartsWith("You see", StringComparison.OrdinalIgnoreCase) || t.Contains('%')) continue;
                        found.Add(t);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Keep graceful fallback empty if MSG is absent in a synthetic fixture.
        }
        string[] result = found.ToArray();
        _ambientMsgCache[cacheKey] = result;
        return result;
    }

    private static Color FalloutFloatColor(int code) => code switch
    {
        2 => new Color("f04838"),              // FLOAT_MSG_RED (hostile / critical)
        3 => new Color("58e058"),              // FLOAT_MSG_GREEN
        4 => new Color("68a8ff"),              // FLOAT_MSG_BLUE
        5 => new Color("c878f8"),              // FLOAT_MSG_PURPLE
        7 or 9 => new Color("f4f4ec"),         // FLOAT_MSG_WHITE / LIGHT_GREY
        10 or 11 or 12 => new Color("b8b8ac"), // FLOAT_MSG_GREY / DARK_GREY
        _ => new Color("f8f078")               // FLOAT_MSG_NORMAL (0) / YELLOW (8) — classic FO2 cream-yellow!
    };
}
