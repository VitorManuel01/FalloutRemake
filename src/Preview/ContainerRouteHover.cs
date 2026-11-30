using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private string? _hoverContainerKey;
    private static bool IsContainer(PreviewObject obj) => obj.Source.Header.Pid >> 24 == 0 && obj.Source.Subtype == 1;
    private PreviewObject? InteractionObjectAtScreen(Vector2 screen)
    {
        // Rule 13: On active 3D Klamath scenes, the actual 3D mesh/model is the single source of truth for hovering,
        // inspecting, looting, and clicking — never force the player to hunt invisible original 2D hex cubes!
        PreviewObject? picked3D = TryPickKlamath3DObject(screen, inspectorMode: false);
        if (picked3D != null) return picked3D;

        PreviewObject? nearest = WorldObjectAtScreen(screen);
        // Suppress ghost hits on invisible original 2D hex placeholders that already have a real placed 3D model!
        if (nearest != null && ArchitectureActive && _klamathInspectorPose.ContainsKey(nearest.Source.Key))
            nearest = null;

        // The source pot shares a hex with a larger scenery placeholder. Resolve only that same-hex overlap.
        if (nearest != null && EntityPresentation.Blocks(nearest.Source) && _layout != null)
            nearest = _layout.Objects.Where(o => (EntityPresentation.Role(o.Source) == EntityVisualRole.LightSource
                    || EntityPresentation.IsBlockingProxy(nearest.Source) && IsContainer(o))
                    && o.Source.Header.Tile == nearest.Source.Header.Tile && VisibleObject(o))
                .OrderBy(o => o.Source.Offset).FirstOrDefault() ?? nearest;

        // Fallen 3D corpses (e.g., Enclave Power Armor bodies beside the Vertibird): let a direct ray hit on their
        // posed 3D armored body bounds win over empty misses or non-interactive scenery placeholders like VERTI10..15.
        if (_layout != null && (nearest == null || (nearest.Kind == PreviewKind.Scenery && !IsContainer(nearest) && !IsLadder(nearest) && !IsScriptedUse(nearest))))
        {
            Vector3 rayOrigin = _camera.ProjectRayOrigin(screen);
            Vector3 rayDir = _camera.ProjectRayNormal(screen);
            float bestCorpseT = float.MaxValue;
            PreviewObject? bestCorpse = null;
            foreach (PreviewObject obj in _layout.Objects)
            {
                if (!FriendlyIsCorpse(obj) || !VisibleObject(obj)) continue;
                if (TryGetCritterWorldAabb(obj, out Aabb corpseBox)
                    && TryRayIntersectAabb(rayOrigin, rayDir, corpseBox.Grow(0.10f), out float t) && t < bestCorpseT)
                {
                    bestCorpseT = t;
                    bestCorpse = obj;
                }
            }
            if (bestCorpse != null) return bestCorpse;
        }
        return nearest;
    }
    private void ApproachContainerFromClick(PreviewObject container, bool run = false)
    {
        ClearRouteHover(); SelectObject(container);
        if (_walker == null) return;
        if (!_walker.Moving)
        {
            int? target = ContainerApproach(container.Source);
            if (!target.HasValue) { NavigationStatus("Sem caminho até o recipiente com os bloqueios atuais."); return; }
            if (target.Value == _walker.CurrentHex) { NavigationStatus("Recipiente ao alcance · J para consultar e recolher"); return; }
            RequestWalk(target.Value, preserveRun: run);
            return;
        }
        int originHex = _walker.Progress > 0 ? _walker.NextHex : _walker.CurrentHex;
        int? movingTarget = _navigation != null && container.Source.Header.Elevation == _elevation
            ? ClosestContainerApproach(container.Source, _navigation.ReachableFrom(originHex), _navigation)
            : null;
        if (!movingTarget.HasValue) { NavigationStatus("Sem caminho até o recipiente com os bloqueios atuais."); return; }
        RequestWalk(movingTarget.Value, preserveRun: run);
    }
    private void PreviewContainerRoute(PreviewObject container)
    {
        if (!_walkMode || _walker?.Moving != false || _navigation == null || _reachable == null || !IsContainer(container))
        { ClearRouteHover(); return; }
        if (_hoverContainerKey == container.Source.Key) return;
        ClearRouteHover();
        string name = OriginalText(container.Source)?.Name ?? "Recipiente"; if (name.Length > 40) name = name[..39] + "…";
        int? target = ContainerApproach(container.Source);
        if (target.HasValue && target.Value != _walker.CurrentHex)
        {
            PreviewGroundRoute(target.Value);
            _hud.HoverHex(container.Source.Header.Tile, _walkMode);
            _hud.RouteHint($"{name} · aproximação em {_hoverPath.Length - 1} passos · clique para aproximar · J depois de chegar");
        }
        else
        {
            _hoverStatus = target.HasValue ? RouteStatus.AlreadyThere : RouteStatus.Unreachable;
            _hoverTargetMaterial!.AlbedoColor = new Color(target.HasValue ? "eacb70bb" : "e4766abb");
            _hoverTarget!.Position = Point(container.Position, .09f); _hoverTarget.Visible = true;
            if (_hoverCost != null)
            {
                bool showHex = _hud.InspectionVisible && !InCombat;
                _hoverCost.Visible = showHex;
                _hoverCost.Text = showHex ? container.Source.Header.Tile.ToString() : "";
            }
            _hud.HoverHex(container.Source.Header.Tile, _walkMode);
            _hud.RouteHint(target.HasValue ? $"{name} · ao alcance · J para consultar e recolher" : $"{name} · sem caminho até o recipiente");
        }
        _hoverContainerKey = container.Source.Key; RememberFramePreview();
    }
    private async Task CheckContainerRouteHover()
    {
        _checkingNavigation = true;
        try
        {
            ResetWalker(); ToggleWalkMode(); SetNavigationGrid(false);
            PreviewObject pot = _layout!.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            _focus = Point(pot.Position, 0); _camera.Size = 24; UpdateCamera();
            Vector3 plannedFocus = _focus;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Vector2 screen = _camera.UnprojectPosition(Point(pot.Position, .125f));
            RouteHoverAtScreen(screen);
            if (_hoverContainerKey != pot.Source.Key || _hoverStatus != RouteStatus.Unreachable || _hoverPath.Length != 0 || _walker!.Moving || _selected != null)
                throw new InvalidDataException($"Blocked pot hover was not picked or altered actor/selection: hover={_hoverContainerKey}, status={_hoverStatus}, path={_hoverPath.Length}, selected={_selected?.Source.Header.Id}, picked={WorldObjectAtScreen(screen)?.Source.Header.Id}, screen={screen}, hud={_hud.MouseOverPanelAt(screen)}, focus={_focus}/{plannedFocus}, camera={_camera.Position}, size={_camera.Size}, follow={_followActor}.");
            RequestWalk(24508); _walker!.Advance(1000); UpdateWalkerPosition(); UseDoor(_layout.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            var before = _campaign!.Location; var doors = _doors!.Capture();
            int target = ContainerApproach(pot.Source)!.Value; int[] expected = _navigation!.FindRoute(_walker.CurrentHex, target).Tiles;
            RouteHoverAtScreen(screen);
            if (_hoverContainerKey != pot.Source.Key || !_hoverPath.SequenceEqual(expected) || _campaign.CollectedCount != 0 || _selected != null || _campaign.Location != before)
                throw new InvalidDataException("Container hover disagreed with real approach or changed world state.");
            FrameRoute();
            if (_framePreview?.TargetKey != pot.Source.Key || !FramingPointsVisible(FramingPoints(_framePreview)))
                throw new InvalidDataException("Container framing lost the target or clipped route/actor.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "container-route.png"));
            _pinnedHoverScreen = null; RouteHoverAtScreen(new Vector2(20, 20)); FrameRoute();
            if (_hoverContainerKey != pot.Source.Key) throw new InvalidDataException("HUD frame action restored a ground route instead of the container target.");
            screen = _camera.UnprojectPosition(Point(pot.Position, .125f)); WalkAtScreen(screen);
            if (_selected?.Source.Key != pot.Source.Key || !_walker.Moving || !_committedRoute.SequenceEqual(expected) || _hoverContainerKey != null)
                throw new InvalidDataException("Container click did not select and follow its previewed approach.");
            _walker.Advance(1000); UpdateWalkerPosition(); RefreshReachability();
            PreviewContainerRoute(pot);
            if (_hoverStatus != RouteStatus.AlreadyThere || _hoverPath.Length != 0 || !_hud.RouteHintText!.Contains("J para consultar"))
                throw new InvalidDataException("Nearby container retained a stale approach.");
            OpenLoot(); RouteHoverAtScreen(screen);
            if (_hoverContainerKey != null || _hoverTarget!.Visible) throw new InvalidDataException("Modal retained a container hover.");
            CloseLoot(); ToggleWalkMode(); PreviewContainerRoute(pot);
            if (_hoverContainerKey != null) throw new InvalidDataException("Inspection retained container route preview.");
            if (!_doors.Capture().Doors.SequenceEqual(doors.Doors) || _campaign.CollectedCount != 0 || _skills.LastCheck != null)
                throw new InvalidDataException("Container approach altered doors, items or skill rolls.");
            MapLayoutWriter.Verify(_map!); SetNavigationGrid(true); ResetWalker();
            GD.Print("CONTAINER_ROUTE_OK: real pot picking, closed-door rejection, shared hover/click/modal approach, T target framing/restoration, selection without auto-loot, near/modal/inspection cleanup, unchanged doors/items/skills/source bytes verified.");
        }
        finally { _checkingNavigation = false; }
    }
}
