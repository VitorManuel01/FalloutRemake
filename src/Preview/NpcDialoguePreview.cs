using System;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Hosts the generalized <see cref="NpcDialogueWindow"/> on <see cref="TemplePreview"/> for Arroyo human NPCs
/// (Hakunin Talking Head + voice/.lip, Mynoc, Nagor, Morlis, Jordan, Lucas, Feargus, Klint and tribal villagers),
/// wiring the classic <c>BARTER</c> button directly into <see cref="BarterWindow"/>.
/// </summary>
public partial class TemplePreview
{
    private NpcDialogueWindow? _npcDialogueWindow;
    private INpcDialogueSession? _npcDialogueSession;

    private void CloseNpcDialogueWindow()
    {
        if (_npcDialogueWindow != null)
        {
            if (GodotObject.IsInstanceValid(_npcDialogueWindow))
            {
                _npcDialogueWindow.StopVoice();
                _npcDialogueWindow.Hide();
                _npcDialogueWindow.QueueFree();
            }
            _npcDialogueWindow = null;
        }
        _npcDialogueSession = null;
    }

    private NpcDialogueWindow? OpenNpcDialogue(PreviewObject obj)
    {
        if (_campaign == null || _directory == null || obj.Kind != PreviewKind.Critter) return null;
        ArroyoNpcSpec? npc = ResolveArroyoNpc(obj);
        if (npc == null) return null;

        // Arroyo Elder keeps her audited ArroyoElderWindow (now upgraded with her vanilla Talking Head + voice/.lip).
        if (npc.Role == ArroyoNpcRole.Elder)
        {
            OpenElderConsultation();
            return null;
        }

        CloseNpcDialogueWindow();
        CloseModularWindow();
        ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;

        var data = new GameData(_directory);
        var sources = new TalkingHeadModSources(data);
        string lang = _objectText?.Language ?? "english";
        sources.TryReadMessageText(lang, npc.DialogMsgFile, out MessageTextFile? messages);

        var session = new PreviewNpcDialogueSession(npc, messages, CanOpenBarter(obj.Source.Key));
        _npcDialogueSession = session;

        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));

        var dialog = new NpcDialogueWindow
        {
            Name = "NpcDialogueWindow",
            Size = size,
            Theme = _hud.GetChild<Control>(0).Theme
        };
        _npcDialogueWindow = dialog;
        _hud.AddChild(dialog);
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        dialog.BarterRequested = () =>
        {
            if (OpenBarterWindow(obj.Source.Key, npc.DisplayName, dialog) != null) dialog.StopVoice();
        };
        dialog.Confirmed += CloseNpcDialogueWindow;
        dialog.Canceled += CloseNpcDialogueWindow;
        dialog.CloseRequested += CloseNpcDialogueWindow;
        dialog.Bind(session, sources);
        var (playerPos, npcPos) = DialogueActorPositions(obj.Source.Key);
        dialog.ConfigureWorldCutout(_camera?.GetWorld3D(), playerPos, npcPos, _yaw, CameraPitch, _camera?.CullMask ?? 1u);
        PopupAboveHud(dialog, new Vector2(640, 480), 1.6f);
        return dialog;
    }

    private (Vector3 PlayerPos, Vector3 NpcPos) DialogueActorPositions(string npcKey)
    {
        Vector3 playerPos = _walkerNode != null && GodotObject.IsInstanceValid(_walkerNode)
            ? new Vector3(_walkerNode.Position.X, 0f, _walkerNode.Position.Z)
            : Vector3.Zero;
        Vector3 npcPos = playerPos;
        if (_creatureModels.TryGetValue(npcKey, out var rig) && GodotObject.IsInstanceValid(rig.Node))
            npcPos = new Vector3(rig.Node.GlobalPosition.X, 0f, rig.Node.GlobalPosition.Z);
        else if (_bodies.TryGetValue(npcKey, out var body) && GodotObject.IsInstanceValid(body))
            npcPos = new Vector3(body.Position.X, 0f, body.Position.Z);
        return (playerPos, npcPos);
    }
}
