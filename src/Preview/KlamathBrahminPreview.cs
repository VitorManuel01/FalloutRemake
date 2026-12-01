using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// The Klamath brahmins' piles (<see cref="WorldSession.BrahminDung"/>): each one is drawn with the FO4 Mirelurk nest pile
/// the Grazing already uses for the same MSTR art (KlamathGrazingCatalog), takes clicks on its mesh (Rule 13) and stands in
/// the layout as scenery, so the Shovel can target it. Also the O key: CE's examine on the critter under the mouse.
/// </summary>
public partial class TemplePreview
{
    private const int DungFid = 0x020002F6;
    private const float DungWidth = 0.86f;
    private Node3D? _dungLayer;
    private readonly Dictionary<string, Node3D> _dungNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<Mesh, Shape3D> _dungPickShapes = new();

    private static bool IsDungKey(string key) => key.StartsWith("dung:", StringComparison.Ordinal);

    /// <summary>Draws the current elevation's piles and keeps them in the layout; cheap when nothing changed.</summary>
    private void RefreshBrahminDung()
    {
        if (_campaign == null || _layout == null) return;
        var piles = _campaign.BrahminDung.Where(p => p.Elevation == _elevation).ToArray();
        var keys = piles.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        bool inLayout = piles.All(p => _layout.Objects.Any(o => o.Source.Key == p.Key));
        if (keys.SetEquals(_dungNodes.Keys) && inLayout && (_dungLayer == null || IsInstanceValid(_dungLayer))) return;

        if (_dungLayer == null || !IsInstanceValid(_dungLayer) || _dungLayer.GetParent() != _world)
        {
            _dungLayer = new Node3D { Name = "BrahminDung" };
            _world.AddChild(_dungLayer);
            _dungNodes.Clear();
        }
        foreach (string stale in _dungNodes.Keys.Where(k => !keys.Contains(k)).ToArray())
        {
            Node3D node = _dungNodes[stale];
            foreach (var pick in _klamath3DPickBodies.Where(p => p.Value.Obj.Source.Key == stale).Select(p => p.Key).ToArray())
                _klamath3DPickBodies.Remove(pick);
            node.QueueFree();
            _dungNodes.Remove(stale);
        }
        var objects = new List<PreviewObject>();
        foreach (SavedBrahminDung pile in piles)
        {
            PreviewObject view = DungPreviewObject(pile);
            objects.Add(view);
            if (_dungNodes.ContainsKey(pile.Key)) continue;
            var node = new Node3D { Name = "Dung_" + pile.Key.Replace(':', '_') };
            _dungLayer.AddChild(node);
            _dungNodes[pile.Key] = node;
            int serial = int.TryParse(pile.Key.AsSpan(pile.Key.LastIndexOf(':') + 1), out int n) ? n : 0;
            string asset = (serial % 3) switch
            {
                0 => KlamathGrazingCatalog.BioGooPile01Asset,
                1 => KlamathGrazingCatalog.BioGooPileSM01Asset,
                _ => KlamathGrazingCatalog.BioGooPileSM02Asset,
            };
            if (LoadArroyoAsset(asset) is not { } model) continue;
            Transform3D tf = GroundedTransform(model, Point(view.Position, 0f), DungWidth, serial * 1.04f, sinkY: 0.015f);
            SpawnKlamathSingleNode(node, "Pile", model, tf, castShadow: true);
            RegisterKlamath3DPickForAsset(node, view, "scenery", model, tf, _dungPickShapes);
        }
        _layout = _layout with { Objects = _layout.Objects.Where(o => !IsDungKey(o.Source.Key)).Concat(objects).ToArray() };
    }

    /// <summary>The pile as flat, non-blocking scenery of PID 0x020002EC on its hex (the layout's stand-in for the object).</summary>
    private PreviewObject DungPreviewObject(SavedBrahminDung pile)
    {
        var header = new ObjectHeader(-1, pile.Tile, 0, 0, 0, 0, 0, 0, DungFid, 0x18, pile.Elevation, KlamathBrahmins.DungPid, -1, 0, 0, 0, -1, -1);
        var source = new MapObject(pile.Key, -1, 0, 0, -1, header, 0, 0, 0, 5, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
        return new PreviewObject(source, PreviewKind.Scenery, FalloutGrid.HexCenter(pile.Tile) - _layout!.Origin, false);
    }

    private void ForgetBrahminDungLayer()
    {
        _dungLayer = null;
        _dungNodes.Clear();
    }

    /// <summary>O: examine the critter under the mouse (CE _obj_examine); its lines go to the message log.</summary>
    private void ExamineCritterUnderMouse()
    {
        if (_campaign == null || InspectorOpen) return;
        ExamineCritterObject(InteractionObjectAtScreen(GetViewport().GetMousePosition()));
    }

    private void ExamineCritterObject(PreviewObject? target)
    {
        if (_campaign == null) return;
        if (target is not { Kind: PreviewKind.Critter } || !VisibleObject(target))
        {
            NavigationStatus("Aponte para uma criatura para olhar.");
            return;
        }
        CritterExamine look = _campaign.ExamineCritter(target.Source.Key);
        if (look.Status != CritterExamineStatus.Ready)
        {
            NavigationStatus(look.Status == CritterExamineStatus.Busy ? "Termine a conversa primeiro." : "Não há o que olhar aí.");
            return;
        }
        foreach (string line in look.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
        foreach (ScriptFloat balloon in _campaign.TakeScriptFloats()) ShowFloatingSpeech(balloon.Speaker, balloon.Text, balloon.Color);
        NavigationStatus(look.Lines.FirstOrDefault() ?? "Nada fora do comum.");
    }
}
