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
    private MeshInstance3D? _hoverLine, _hoverTarget;
    private StandardMaterial3D? _hoverTargetMaterial;
    private int? _hoverHex;
    private int[] _hoverPath = Array.Empty<int>();
    private RouteStatus? _hoverStatus;
    // The original's movement cursor: a red hexagon outline on the hovered hex (crossed out when it cannot be reached),
    // with the move's AP cost inside during a fight. The previewed path is still computed (the walk follows it) but,
    // as in the original, it is not drawn: the line keeps its state for the checks on render layer 0, which no camera sees.
    private const string CursorReady = "e8402f", CursorExit = "eacb70", CursorRefused = "a3261d";
    private MeshInstance3D? _hoverCross;
    private Label3D? _hoverCost;
    private void BuildRouteHover(ResourceScope resources)
    {
        _hoverTargetMaterial ??= _resources.Own(new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled });
        _hoverTarget = new MeshInstance3D { Name = "RoutePreviewTarget", Visible = false, Mesh = resources.Own(HexOutlineMesh(.56f, .47f)),
            MaterialOverride = _hoverTargetMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _hoverCross = new MeshInstance3D { Name = "Refused", Visible = false, MaterialOverride = _hoverTargetMaterial,
            Mesh = resources.Own(CrossMesh(.26f, .045f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _hoverCost = new Label3D { Name = "Cost", Visible = false, Position = new Vector3(0, .05f, 0), FontSize = 30, PixelSize = .011f, OutlineSize = 6,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Modulate = new Color("ffd9c8") };
        _hoverTarget.AddChild(_hoverCross); _hoverTarget.AddChild(_hoverCost);
        _hoverLine = new MeshInstance3D { Name = "RoutePreviewLine", Visible = false, Layers = 0,
            MaterialOverride = resources.Own(new StandardMaterial3D { AlbedoColor = new Color("65d4e2"), NoDepthTest = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled }),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _world.AddChild(_hoverLine); _world.AddChild(_hoverTarget);
    }

    // A flat hexagon ring around the hex center, corners toward +-X like the grid's hexes (HexCenter).
    private static ArrayMesh HexOutlineMesh(float outer, float inner)
    {
        var vertices = new System.Collections.Generic.List<Vector3>();
        for (int k = 0; k < 6; k++)
        {
            float a = k * Mathf.Pi / 3, b = (k + 1) * Mathf.Pi / 3;
            Vector3 oa = new(Mathf.Cos(a) * outer, 0, Mathf.Sin(a) * outer), ob = new(Mathf.Cos(b) * outer, 0, Mathf.Sin(b) * outer);
            Vector3 ia = oa * (inner / outer), ib = ob * (inner / outer);
            vertices.AddRange(new[] { oa, ob, ib, oa, ib, ia });
        }
        return FlatMesh(vertices.ToArray());
    }

    private static ArrayMesh CrossMesh(float half, float width)
    {
        var vertices = new System.Collections.Generic.List<Vector3>();
        foreach (float angle in new[] { Mathf.Pi / 4, -Mathf.Pi / 4 })
        {
            Vector3 along = new(Mathf.Cos(angle) * half, 0, Mathf.Sin(angle) * half), across = new(-Mathf.Sin(angle) * width, 0, Mathf.Cos(angle) * width);
            vertices.AddRange(new[] { -along - across, along - across, along + across, -along - across, along + across, -along + across });
        }
        return FlatMesh(vertices.ToArray());
    }

    private static ArrayMesh FlatMesh(Vector3[] vertices)
    {
        var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        var mesh = new ArrayMesh(); mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    // Places the cursor on a hex (null hides it): red when the move is possible, crossed out otherwise, with a cost label.
    private void SetHexCursor(int? hex, string color, bool refused, string? cost = null)
    {
        if (_hoverTarget == null || _layout == null) return;
        _hoverTarget.Visible = hex is int;
        _hud.HoverHex(hex, _walkMode);
        if (hex is not int target) return;
        _hoverTargetMaterial!.AlbedoColor = new Color(color);
        GroundPoint targetLocal = FalloutGrid.HexCenter(target) - _layout.Origin;
        _hoverTarget.Position = Point(targetLocal, SampleWalkableGroundY(targetLocal) + .03f);
        _hoverCross!.Visible = refused;
        string? label = cost ?? (_hud.InspectionVisible && !InCombat ? target.ToString() : null);
        _hoverCost!.Visible = label != null; _hoverCost.Text = label ?? "";
    }
    private void ClearRouteHover(bool keepFramePlan = false)
    {
        if (!keepFramePlan) _framePreview = null;
        _pinnedHoverScreen = null;
        _hoverHex = null; _hoverPath = Array.Empty<int>(); _hoverStatus = null; _hoverDoorKey = null; _hoverContainerKey = null;
        if (_hoverLine != null) { _hoverLine.Visible = false; _hoverLine.Mesh = null; }
        if (_hoverTarget != null) _hoverTarget.Visible = false;
        _hud.RouteHint(null);
        _hud.HoverHex(null, _walkMode);
        RefreshFrameRouteAction();
    }
    private int? GroundHexAtScreen(Vector2 screen)
    {
        if (_layout == null) return null;
        Vector3 origin = _camera.ProjectRayOrigin(screen), direction = _camera.ProjectRayNormal(screen);
        if (TryPickTempleWalkableHex(origin, direction, out int stairHex)) return stairHex;
        if (Math.Abs(direction.Y) < .001f) return null;
        float distance = -origin.Y / direction.Y;
        if (distance < 0 || distance > _camera.Far) return null;
        Vector3 point = origin + direction * distance;
        return FalloutGrid.HexAt(new GroundPoint(point.X + _layout.Origin.X, point.Z + _layout.Origin.Z));
    }
    private Vector2 _lastRouteHoverScreen = new(-9999f, -9999f);
    private Vector3 _lastRouteHoverCamPos;
    private float _lastRouteHoverCamSize;
    private int _lastRouteHoverHex = -1;

    private void RouteHoverAtScreen(Vector2 screen)
    {
        if (!_walkMode || _walker == null || InspectorOpen) { ClearRouteHover(); _lastRouteHoverHex = -1; return; }
        if (_walker.Moving)
        {
            _lastRouteHoverHex = -1;
            if (_hud.MouseOverPanelAt(screen)) { ClearRouteHover(); return; }
            int? movingTarget = GroundHexAtScreen(screen);
            bool blocked = false;
            if (movingTarget.HasValue)
            {
                int hex = movingTarget.Value;
                bool exitReachable = _exitZoneMap != null && _reachable != null && _exitZoneMap.ContainsHex(hex)
                    && _exitZoneMap.HasReachableExitFor(hex, _navigation!, _reachable);
                blocked = !exitReachable && (_navigation?.Walkable(hex) != true || !IsHexInPlayableBounds(hex)
                    || (_reachable != null && _reachable.Distance(hex) < 0));
            }
            SetHexCursor(movingTarget, blocked ? CursorRefused : CursorReady, blocked); return;
        }
        if (_pinnedHoverScreen.HasValue)
        { if (_pinnedHoverScreen.Value.DistanceSquaredTo(screen) <= 16) return; _pinnedHoverScreen = null; }
        if (_hud.MouseOverPanelAt(screen)) { ClearRouteHover(true); _lastRouteHoverHex = -1; return; }
        if (!GetViewport().GetVisibleRect().HasPoint(screen)) { ClearRouteHover(); _lastRouteHoverHex = -1; return; }
        // Avoid redundant 3D physics raycasts every frame when pointer, camera and walker hex are completely stationary.
        if (!_test && !_checkingNavigation
            && _lastRouteHoverHex == _walker.CurrentHex
            && screen.DistanceSquaredTo(_lastRouteHoverScreen) < 0.25f
            && _camera.Position.IsEqualApprox(_lastRouteHoverCamPos)
            && Mathf.IsEqualApprox(_camera.Size, _lastRouteHoverCamSize))
            return;
        _lastRouteHoverScreen = screen;
        _lastRouteHoverCamPos = _camera.Position;
        _lastRouteHoverCamSize = _camera.Size;
        _lastRouteHoverHex = _walker.CurrentHex;
        PreviewObject? picked = InteractionObjectAtScreen(screen);
        if (picked is { Kind: PreviewKind.Door } door) { PreviewDoorRoute(door); return; }
        if (picked != null && IsContainer(picked)) { PreviewContainerRoute(picked); return; }
        PreviewGroundRoute(GroundHexAtScreen(screen) ?? -1);
    }
    private void PreviewGroundRoute(int target)
    {
        if (!_walkMode || _walker?.Moving != false || _navigation == null || _reachable == null || _hoverTarget == null)
        { ClearRouteHover(); return; }
        if (_hoverDoorKey != null || _hoverContainerKey != null) ClearRouteHover();
        if (_hoverHex == target) return;
        ClearRouteHover(); _hoverHex = target;
        if (!HexNavigation.Valid(target)) { _hoverStatus = RouteStatus.OutsideGrid; _hud.RouteHint("Fora da malha do mapa"); return; }
        if (!IsHexInPlayableBounds(target))
        {
            _hoverStatus = RouteStatus.OutsideGrid;
            SetHexCursor(target, CursorRefused, true);
            _hud.RouteHint("Fora dos limites do mapa");
            return;
        }
        int routeTarget = target;
        int exitHintHex = target;
        bool inExitZone = _navigation.IsExit(target);
        if (_exitZoneMap != null && _exitZoneMap.TryGetZone(target, out ExitZoneMap.ExitZoneEntry zoneEntry))
        {
            inExitZone = true;
            exitHintHex = _navigation.IsExit(target) ? target : zoneEntry.AnchorHex;
            Func<int, bool>? outsideBounds = ShouldEnforcePlayableScrollBounds ? (hex => !IsHexInPlayableBounds(hex)) : null;
            int? resolved = _exitZoneMap.ResolveWalkableExitTarget(target, _navigation, _reachable, outsideBounds);
            if (resolved.HasValue)
            {
                routeTarget = resolved.Value;
                exitHintHex = _navigation.IsExit(routeTarget)
                    ? routeTarget
                    : (_exitZoneMap.TryGetZone(routeTarget, out ExitZoneMap.ExitZoneEntry resolvedZone) ? resolvedZone.AnchorHex : zoneEntry.AnchorHex);
            }
        }
        _hoverStatus = !_navigation.Walkable(routeTarget) ? RouteStatus.Blocked : _reachable.Distance(routeTarget) < 0 ? RouteStatus.Unreachable
            : routeTarget == _walker.CurrentHex ? RouteStatus.AlreadyThere : RouteStatus.Ready;
        bool ready = _hoverStatus is RouteStatus.Ready or RouteStatus.AlreadyThere;
        bool exit = inExitZone;
        SetHexCursor(target, !ready ? CursorRefused : exit ? CursorExit : CursorReady, !ready);
        if (ready) _hoverPath = _reachable.PathTo(routeTarget);
        if (_hoverPath.Length > 1)
        {
            // _hoverLine sits on layer 0 (invisible to every camera) solely for automated route checks; skip GPU mesh churn in normal play.
            if (_test || _checkingNavigation || _hoverLine!.Layers != 0)
            {
                using var mesh = CreateRouteMesh(_hoverPath, .18f);
                _hoverLine!.Mesh = mesh;
            }
            _hoverLine!.Visible = true;
        }
        string hint = _hoverStatus switch
        {
            RouteStatus.Ready => _navigation.IsHazard(routeTarget)
                ? $"Armadilha descoberta · {_hoverPath.Length - 1} passos · clique para pisar deliberadamente"
                : $"{(exit ? "Saída" : "Prévia")} · {_hoverPath.Length - 1} passos · clique para caminhar",
            RouteStatus.AlreadyThere => "O personagem já está neste hex",
            RouteStatus.Blocked => $"Bloqueado · {BlockerLabel(routeTarget)}",
            _ => "Sem caminho com as portas e bloqueadores atuais"
        };
        _hud.RouteHint(exit ? ExitRouteHint(exitHintHex, _hoverStatus.Value, _hoverPath.Length - 1) : hint);
        RememberFramePreview();
    }
    private async Task CheckRouteHover()
    {
        _checkingNavigation = true;
        try
        {
            ResetWalker(); ToggleWalkMode(); SetNavigationGrid(false);
            var location = _campaign!.Location; var doors = _doors!.Capture(); var reach = _reachable;
            _focus = Point(FalloutGrid.HexCenter(24508) - _layout!.Origin, 0); _camera.Size = 40; UpdateCamera();
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Vector2 screen = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(24508) - _layout.Origin, 0));
            RouteHoverAtScreen(screen);
            if (_hoverHex != 24508 || _hoverStatus != RouteStatus.Ready || _hoverPath.Length != 24 || !_hoverLine!.Visible
                || !_hoverTarget!.Visible || _navigationOverlay!.Visible || _walker!.Moving || _campaign.Location != location)
                throw new InvalidDataException("Ground hover preview moved the actor or disagreed with the real 23-step route.");
            int[] preview = _hoverPath.ToArray();
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "route-preview.png"));
            RouteHoverAtScreen(new Vector2(20, 20));
            if (_hoverTarget.Visible || _hud.RouteHintText != null) throw new InvalidDataException("HUD hover retained a world preview.");
            PreviewGroundRoute(24308);
            if (_hoverStatus != RouteStatus.Blocked || _hoverLine.Visible) throw new InvalidDataException("Closed door showed a traversable route.");
            int unreachable = Enumerable.Range(0, 40000).First(t => _navigation!.Walkable(t) && _reachable!.Distance(t) < 0);
            PreviewGroundRoute(unreachable);
            if (_hoverStatus != RouteStatus.Unreachable || _hoverPath.Length != 0) throw new InvalidDataException("Disconnected destination showed a path.");
            PreviewGroundRoute(31306);
            if (_hoverStatus != RouteStatus.Ready || _hoverPath.Length != 13 || !_hud.RouteHintText!.StartsWith("Saída"))
                throw new InvalidDataException("Exit preview disagreed with its terminal route.");
            PreviewGroundRoute(-1);
            if (_hoverStatus != RouteStatus.OutsideGrid || _hoverTarget.Visible) throw new InvalidDataException("Outside-grid hover retained a marker.");
            PreviewGroundRoute(24508);
            if (!ReferenceEquals(reach, _reachable) || !_doors.Capture().Doors.SequenceEqual(doors.Doors) || _skills.LastCheck != null)
                throw new InvalidDataException("Hover recomputed reachability or altered doors/skills.");
            HexRoute clicked = RequestWalk(24508);
            if (!clicked.Tiles.SequenceEqual(preview) || _hoverTarget.Visible) throw new InvalidDataException("Clicked path differed from its preview.");
            PreviewGroundRoute(28906);
            if (_hoverTarget.Visible) throw new InvalidDataException("Hover remained active during movement.");
            StopWalking(); PreviewGroundRoute(24508); ToggleWalkMode();
            if (_hoverTarget.Visible || _hud.RouteHintText != null) throw new InvalidDataException("Inspect mode retained a path preview.");
            ChangeElevation(1);
            if (_hoverTarget != null || _hud.RouteHintText != null) throw new InvalidDataException("Other elevation retained actor route preview.");
            MapLayoutWriter.Verify(_map!); SetNavigationGrid(true); ResetWalker();
            GD.Print("ROUTE_HOVER_OK: screen projection, 23-step preview/click agreement, blocked/unreachable/exit/outside targets, cached reachability, HUD, moving/inspection guards, actor, skills, doors and source bytes verified.");
        }
        finally { _checkingNavigation = false; }
    }
}
