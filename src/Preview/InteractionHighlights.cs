using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private CombatTargetPresentation? _interactionDull, _interactionGold, _interactionRed;
    private bool _interactablesHighlighted;
    private void ClearInteractionHighlights()
    {
        _interactionDull?.Clear(); _interactionGold?.Clear(); _interactionRed?.Clear();
        _interactablesHighlighted = false;
    }
    private void RefreshInteractionHighlights(bool? requested = null)
    {
        bool show = requested ?? Input.IsPhysicalKeyPressed(Key.Alt);
        if (!show || InspectorOpen || _layout == null)
        { if (_interactablesHighlighted) ClearInteractionHighlights(); return; }
        CombatTargetPresentation Add(uint layer, Color color)
        {
            var view = new CombatTargetPresentation { SourceCamera = _camera, MaskLayer = layer, OutlineColor = color,
                MeshAllowed = mesh => mesh.Name != "Arch_Frame" };
            AddChild(view); return view;
        }
        _interactionDull ??= Add(1u << 16, new(.58f, .51f, .24f, .65f));
        _interactionGold ??= Add(1u << 17, new(1f, .72f, .13f, 1));
        _interactionRed ??= Add(1u << 18, new(.95f, .035f, .025f, 1));
        var dull = new Dictionary<string, Node3D>(); var gold = new Dictionary<string, Node3D>(); var red = new Dictionary<string, Node3D>();
        foreach (var obj in FriendlyInteractables())
        {
            string key = obj.Source.Key;
            Node3D? root = _kitDoors.TryGetValue(key, out var door) ? door.Model : _bodies.GetValueOrDefault(key);
            if (root == null) continue;
            bool loot = FriendlyContainsLoot(obj);
            if (obj.Kind == PreviewKind.Critter && loot) red[key] = root;
            else if (loot) gold[key] = root;
            else dull[key] = root;
        }
        foreach (var node in _groundNodes)
            if (IsInstanceValid(node) && node.IsVisibleInTree()) gold["ground:" + node.GetInstanceId()] = node;
        foreach (var node in _placedUseNodes.Values)
            if (IsInstanceValid(node) && node.IsVisibleInTree()) gold["use:" + node.GetInstanceId()] = node;
        _interactionDull.ShowTargets(dull, false, Vector2.Zero);
        _interactionGold.ShowTargets(gold, false, Vector2.Zero);
        _interactionRed.ShowTargets(red, false, Vector2.Zero);
        _interactablesHighlighted = true;
    }
    private void RefreshWorldCursor() => RefreshWorldCursor(GetViewport().GetMousePosition());

    private void RefreshWorldCursor(Vector2 screen)
    {
        bool world = !InspectorOpen && !_hud.MouseOverPanelAt(screen);
        bool skillTarget = world && !_walkMode && !InCombat && _pendingSkillUse.HasValue;
        _classicCursor.SetWorldState(world && (_walkMode || _combatTargets.ReticleVisible),
            world && !skillTarget && (FriendlyHandReady || InCombat && !_walkMode && _combatGroundHover), skillTarget);
    }
}
