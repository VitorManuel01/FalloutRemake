using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private CombatTargetPresentation? _interactionDull, _interactionGold, _interactionRed, _interactionObjectives;
    private Node3D? _exitHighlightMarkers;
    private int _exitHighlightElevation = -1;
    private bool _interactablesHighlighted;
    private string _interactionHighlightKey = "";
    private void ClearInteractionHighlights()
    {
        _interactionDull?.Clear(); _interactionGold?.Clear(); _interactionRed?.Clear(); _interactionObjectives?.Clear();
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers)) _exitHighlightMarkers.Visible = false;
        _interactablesHighlighted = false;
        _interactionHighlightKey = "";
    }
    private void EnsureExitHighlightMarkers()
    {
        if (_layout == null || _world == null) return;
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers)
            && _exitHighlightMarkers.GetParent() == _world && _exitHighlightElevation == _elevation) return;
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers)) _exitHighlightMarkers.QueueFree();
        _exitHighlightElevation = _elevation;
        _exitHighlightMarkers = new Node3D { Name = "ExitHighlightMarkers", Visible = false };
        _world.AddChild(_exitHighlightMarkers);
        using var resources = new ResourceScope();
        var mesh = resources.Own(new CylinderMesh { TopRadius = .46f, BottomRadius = .46f, Height = .03f, RadialSegments = 6 });
        var mat = resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(.22f, .78f, .96f, .45f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        });
        foreach (var obj in _layout.Objects.Where(o => o.Kind == PreviewKind.Exit))
        {
            _exitHighlightMarkers.AddChild(new MeshInstance3D
            {
                Name = $"ExitHighlight_{obj.Source.Offset}",
                Position = Point(obj.Position, .025f),
                Mesh = mesh,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            });
        }
    }
    private string InteractionHighlightSignature() =>
        $"{_campaign?.CurrentMap ?? -1}:{_elevation}:{_campaign?.Current.Items.Revision ?? -1}:{_campaign?.Defeated.Count ?? 0}:{_campaign?.Traps.Count ?? 0}:{_groundNodes.Count}:{_placedUseNodes.Count}:{_replacementNodes.Count}:{_campaign?.TempleRevision ?? 0}";

    private void RefreshInteractionHighlights(bool? requested = null)
    {
        bool show = requested ?? Input.IsPhysicalKeyPressed(Key.Alt);
        if (!show || InspectorOpen || _layout == null)
        { if (_interactablesHighlighted) ClearInteractionHighlights(); return; }

        // While ALT is held and world interactables haven't changed, ONLY sync the 4 overlay cameras instead of
        // scanning all 1,800+ map objects and recursing through 144-bone rigs 60 times/second (eliminates ALT freeze!).
        string signature = InteractionHighlightSignature();
        if (_interactablesHighlighted && requested == null && signature == _interactionHighlightKey)
        {
            _interactionDull?.SyncCamera();
            _interactionGold?.SyncCamera();
            _interactionRed?.SyncCamera();
            _interactionObjectives?.SyncCamera();
            return;
        }
        _interactionHighlightKey = signature;
        CombatTargetPresentation Add(uint layer, Color color)
        {
            var view = new CombatTargetPresentation { SourceCamera = _camera, MaskLayer = layer, OutlineColor = color,
                ResolutionScale = 0.5f, MeshAllowed = mesh => mesh.Name != "Arch_Frame" };
            AddChild(view); return view;
        }
        _interactionDull ??= Add(1u << 16, new(.58f, .51f, .24f, .65f));
        _interactionGold ??= Add(1u << 17, new(1f, .72f, .13f, 1));
        _interactionRed ??= Add(1u << 18, new(.95f, .035f, .025f, 1));
        _interactionObjectives ??= Add(1u << 15, new(.22f, .78f, .96f, .95f));
        var dull = new Dictionary<string, Node3D>();
        var gold = new Dictionary<string, Node3D>();
        var red = new Dictionary<string, Node3D>();
        var objectives = new Dictionary<string, Node3D>();
        foreach (var obj in FriendlyInteractables())
        {
            string key = obj.Source.Key;
            Node3D? root = _kitDoors.TryGetValue(key, out var door) ? door.Model : _bodies.GetValueOrDefault(key);
            if (root == null) continue;
            if (obj.Kind == PreviewKind.Door)
            {
                objectives[key] = root;
                continue;
            }
            bool loot = FriendlyContainsLoot(obj);
            if (obj.Kind == PreviewKind.Critter && loot) red[key] = root;
            else if (loot) gold[key] = root;
            else dull[key] = root;
        }
        foreach (var node in _groundNodes)
            if (IsInstanceValid(node) && node.IsVisibleInTree()) gold["ground:" + node.GetInstanceId()] = node;
        foreach (var node in _placedUseNodes.Values)
            if (IsInstanceValid(node) && node.IsVisibleInTree()) gold["use:" + node.GetInstanceId()] = node;
        if (_campaign != null)
        {
            if (_trapPlates == null || !IsInstanceValid(_trapPlates) || _trapPlates.GetParent() != _world) RefreshTrapPlates();
            if (_trapPlates != null && IsInstanceValid(_trapPlates))
            {
                foreach (var (trap, plate) in _campaign.Traps)
                {
                    if (plate == TrapPlate.Hidden || trap.Elevation != _elevation) continue;
                    if (_trapPlates.FindChild($"TrapPlate_{trap.Sid:X8}", false, false) is Node3D plateNode)
                        objectives[$"trap:{trap.Sid:X8}"] = plateNode;
                }
            }
            foreach (SceneryReplacement replacement in _campaign.Current.Scenery.Capture())
            {
                if (replacement.Location.Elevation != _elevation) continue;
                Node3D? opened = ArchitectureActive && _architecture?.FindChild($"BlastedWall_{replacement.Location.Hex}", false, false) is Node3D blasted
                    ? blasted
                    : _replacementNodes.GetValueOrDefault(replacement.Id);
                if (opened != null && IsInstanceValid(opened) && opened.IsVisibleInTree())
                    objectives[$"passage:{replacement.ReplacesKey}"] = opened;
            }
        }
        EnsureExitHighlightMarkers();
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers))
        {
            _exitHighlightMarkers.Visible = true;
            foreach (var obj in _layout.Objects.Where(o => o.Kind == PreviewKind.Exit))
            {
                if (_exitHighlightMarkers.FindChild($"ExitHighlight_{obj.Source.Offset}", false, false) is not MeshInstance3D pad) continue;
                bool valid = VisibleObject(obj)
                    && _campaign?.PreviewExitAt(_elevation, obj.Source.Header.Tile).Status is ExitStatus.Ready or ExitStatus.ExternalMap;
                pad.Visible = valid;
                if (valid) objectives[obj.Source.Key] = pad;
            }
        }
        _interactionDull.ShowTargets(dull, false, Vector2.Zero);
        _interactionGold.ShowTargets(gold, false, Vector2.Zero);
        _interactionRed.ShowTargets(red, false, Vector2.Zero);
        _interactionObjectives.ShowTargets(objectives, false, Vector2.Zero);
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
