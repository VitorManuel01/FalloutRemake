using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private HexNavigation? _navigation;
    private HexReachability? _reachable;
    private HexWalker? _walker;
    private Node3D? _walkerNode;
    private MultiMeshInstance3D? _navigationOverlay;
    private CylinderMesh? _navOverlayHexMesh;
    private StandardMaterial3D? _navOverlayMaterial;
    private bool _navigationOverlayDirty;
    private static readonly Color BlockedHexColor = new("c76a5a");
    private static readonly Color ExitHexColor = new("eacb70");
    private static readonly Color ReachableHexColor = new("5bbb96");
    private MeshInstance3D? _routeVisual;
    private bool _walkMode, _checkingNavigation;

    private void BuildNavigation()
    {
        ResetFriendlyInteraction(); ClearInteractionHighlights(); SetPlayerRunning(false);
        _lastMovementClickHex = null; _lastMovementClickTime = 0;
        using var resources = new ResourceScope();
        _committedRoute = Array.Empty<int>();
        ClearRouteHover(); _hoverLine = null; _hoverTarget = null;
        HexNavigation? prebuiltNav = _navigation;
        _walker = null; _navigation = null; _reachable = null; _walkerNode = null; _navigationStale = false;
        _navigationOverlay = null; _navigationOverlayDirty = false; _routeVisual = null; _walkMode = false;
        ApplyDoorVisuals();
        if (_map == null || _layout == null || _travel == null || _elevation != _travel.Location.Elevation)
        {
            RefreshDoorAction(); NavigationStatus($"Inspeção · o personagem permanece na elevação {_travel?.Location.Elevation ?? 0}."); return;
        }
        _navigation = prebuiltNav ?? _doors!.Navigation(_elevation);
        int start = _travel.Location.Hex;
        if (!_navigation.Walkable(start)) { NavigationStatus("Entrada bloqueada nos dados; marcador não criado."); return; }
        _walker = new HexWalker(_navigation, start);
        GroundPoint startLocal = _walker.Position - _layout.Origin;
        _walkerNode = new Node3D { Name = "NavigationMarker", Position = Point(startLocal, SampleWalkableGroundY(startLocal)) }; _world.AddChild(_walkerNode);
        _walkerNode.AddChild(new MeshInstance3D
        {
            Position = new Vector3(0, .6f, 0), Mesh = resources.Own(new CapsuleMesh { Radius = .27f, Height = 1.1f }),
            MaterialOverride = resources.Own(new StandardMaterial3D { AlbedoColor = new Color("50d7ea"), Roughness = .6f,
                EmissionEnabled = true, Emission = new Color("167889"), EmissionEnergyMultiplier = .6f })
        });
        _walkerNode.AddChild(new MeshInstance3D { Position = new Vector3(0, .02f, 0),
            Mesh = resources.Own(new CylinderMesh { TopRadius = .43f, BottomRadius = .43f, Height = .025f, RadialSegments = 32 }),
            MaterialOverride = resources.Own(new StandardMaterial3D { AlbedoColor = new Color("c2f7ff"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }) });
        ConfigurePlayerModel();
        // The committed route is the walk's state, not drawn (render layer 0): the original shows no path.
        _routeVisual = new MeshInstance3D { Name = "PlannedRoute", Visible = false, Layers = 0,
            MaterialOverride = resources.Own(new StandardMaterial3D { AlbedoColor = new Color("c47920"), NoDepthTest = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }) }; _world.AddChild(_routeVisual);
        BuildRouteHover(resources);
        RefreshReachability(); UpdateWalkerPosition();
        if (_playerRig != null && _walkerNode != null)
        {
            _playerRig.Last = _walkerNode.Position;
            _playerRig.Lag = Vector3.Zero;
            _playerRig.Moving = 0;
            _playerRig.Model.Position = new Vector3(0, _playerRig.Floor, 0);
        }
        _trapPlates = null; RefreshTrapPlates();
        ApplyDoorVisuals(); RefreshDoorAction();
        NavigationStatus($"Personagem no hex {start} · M para caminhar · {_reachable!.Count} hexes alcançáveis");
    }

    private void NavigationStatus(string text)
    {
        _hud.Navigation(_walker != null, _walkMode, text);
        _hud.Modular.AppendLog("exploration", PlayerNavigationMessage(text));
        _hud.StopAction(_walker?.Moving == true, _walker?.StopRequested == true);
        RefreshTravelAction(); RefreshCheckpointActions();
        RefreshFrameRouteAction();
        RefreshUseClock();
        RefreshSpeechAction();
    }

    private void RefreshReachability()
    {
        if (_navigation == null || _walker == null || _layout == null) return;
        ClearRouteHover();
        RebuildExitZoneMap();
        Func<int, bool>? outsideBounds = ShouldEnforcePlayableScrollBounds ? (hex => !IsHexInPlayableBounds(hex)) : null;
        _reachable = _navigation.ReachableFrom(_walker.CurrentHex, outsideBounds);
        _navOverlayMaterial ??= _resources.Own(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            NoDepthTest = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        });
        if (_navigationOverlay == null || !IsInstanceValid(_navigationOverlay))
        {
            _navigationOverlay = new MultiMeshInstance3D
            {
                Name = "HexPassability",
                Visible = _walkMode && _showNavigationGrid,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = _navOverlayMaterial
            };
            _world.AddChild(_navigationOverlay);
        }
        else
        {
            _navigationOverlay.Visible = _walkMode && _showNavigationGrid;
        }
        _navigationOverlayDirty = true;
        if (_walkMode && _showNavigationGrid)
            PopulateNavigationOverlay();
    }

    private void PopulateNavigationOverlay()
    {
        if (_navigation == null || _reachable == null || _layout == null || _navigationOverlay == null || !IsInstanceValid(_navigationOverlay))
            return;
        _navigationOverlayDirty = false;
        var cells = new List<(int Hex, Color Color)>(2048);
        for (int tile = 0; tile < 40000; tile++)
        {
            if (!_navigation.Walkable(tile)) cells.Add((tile, BlockedHexColor));
            else if (_reachable.Distance(tile) >= 0)
                cells.Add((tile, _navigation.IsExit(tile) ? ExitHexColor : ReachableHexColor));
        }
        _navOverlayHexMesh ??= _resources.Own(new CylinderMesh { TopRadius = .19f, BottomRadius = .19f, Height = .01f, RadialSegments = 6 });
        MultiMesh? instances = _navigationOverlay.Multimesh;
        if (instances == null)
        {
            instances = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = _navOverlayHexMesh
            };
            _navigationOverlay.Multimesh = instances;
        }
        instances.InstanceCount = cells.Count;
        for (int i = 0; i < cells.Count; i++)
        {
            instances.SetInstanceTransform(i, new Transform3D(Basis.Identity, Point(FalloutGrid.HexCenter(cells[i].Hex) - _layout.Origin, .035f)));
            instances.SetInstanceColor(i, cells[i].Color);
        }
    }

    private void ToggleWalkMode()
    {
        if (_walker == null) return;
        CancelFriendlyInteraction();
        if (TargetingWorldObject && !_walkMode) CancelSkilldexTargeting();
        ClearRouteHover();
        _walkMode = !_walkMode;
        bool showGrid = _walkMode && _showNavigationGrid;
        if (showGrid && _navigationOverlayDirty) PopulateNavigationOverlay();
        _navigationOverlay!.Visible = showGrid;
        if (_routeVisual != null) _routeVisual.Visible = _walkMode && _routeVisual.Mesh != null;
        NavigationStatus(_walkMode ? "Modo movimento" : "Modo observação");
    }

    /// <summary>Bag stacks of the new game's starting kit (the Temple spear), which the bag lists after the collected items.</summary>
    private int StartingStacks => _campaign!.Carried.Count(_campaign.IsStartingItem);

    private void ResetWalker()
    {
        if (_campaign == null) return;
        _suppressAutoExitHex = -1;
        _thrownGroundVisuals.Clear();
        _lastThrownFlight = null;
        ClearExplosionVfx();
        DiscardCombat();
        SetCameraFollow(false);
        _campaign.Reset(); _skills.Reset(); BindCurrentArea(); RefreshDoorAction();
        ChangeElevation(_travel!.Location.Elevation); FocusEntry();
        NavigationStatus($"Marcador reiniciado · {_reachable!.Count} hexes alcançáveis");
    }

    private void WalkAtScreen(Vector2 screen, bool run = false)
    {
        if (_layout == null || _walker == null) return;
        PreviewObject? picked = InteractionObjectAtScreen(screen);
        if (picked is { Kind: PreviewKind.Door } door) { ApproachDoor(door, run); return; }
        if (picked != null && IsContainer(picked)) { ApproachContainerFromClick(picked, run); return; }
        int target = GroundHexAtScreen(screen) ?? -1;
        // If the player clicked directly on a small scenery obstacle (tree, rock, fence post) in walk mode,
        // smoothly step to the closest reachable adjacent hex instead of stalling on the blocked tile.
        if (HexNavigation.Valid(target) && _navigation != null && _reachable != null
            && !_navigation.Walkable(target) && IsHexInPlayableBounds(target)
            && (_exitZoneMap == null || !_exitZoneMap.ContainsHex(target))
            && !_layout.Objects.Any(o => o.Kind == PreviewKind.Door && o.Source.Header.Elevation == _elevation && o.Source.Header.Tile == target))
        {
            int anchor = _walker.Moving ? _walker.NextHex : _walker.CurrentHex;
            int bestAdj = -1;
            int bestDist = int.MaxValue;
            for (int dir = 0; dir < 6; dir++)
            {
                if (FalloutGrid.Neighbor(target, dir) is not int adj) continue;
                if (adj == anchor || !_navigation.Walkable(adj) || _navigation.IsExit(adj) || !IsHexInPlayableBounds(adj)) continue;
                int d = _reachable.Distance(adj);
                if (d >= 0 && d < bestDist) { bestDist = d; bestAdj = adj; }
            }
            if (bestAdj >= 0) target = bestAdj;
        }
        RequestWalk(target, preserveRun: run);
    }

    private HexRoute RequestWalk(int target, bool preserveRun = false)
    {
        CancelFriendlyInteraction();
        if (_walker == null || _navigation == null) return new(RouteStatus.OutsideGrid, Array.Empty<int>());
        if (PlayerReloadAnimating) return new(RouteStatus.Busy, Array.Empty<int>());
        if (CombatRefuses("caminhar livremente")) return new(RouteStatus.Busy, Array.Empty<int>());
        ClearRouteHover();
        RebuildWalkerNavigation();
        Func<int, bool>? outsideBounds = ShouldEnforcePlayableScrollBounds ? (hex => !IsHexInPlayableBounds(hex)) : null;
        // Multi-row Fallout 2 exit bands: clicking any hex inside the grey/brown exit zone resolves straight to the
        // first reachable hex of that same exit band along the direct line from the actor's current/next hex, avoiding
        // StopAtExits detours around open-sided or wide exit strips.
        if (_exitZoneMap != null && _reachable != null && _exitZoneMap.ContainsHex(target))
        {
            int walkOrigin = _walker.Moving && !WalkWaitsForOpeningDoor() && _walker.Progress > 0
                ? _walker.NextHex
                : _walker.CurrentHex;
            int? resolvedExit = _exitZoneMap.ResolveWalkableExitTarget(target, _navigation, _reachable, outsideBounds, walkOrigin);
            if (resolvedExit.HasValue) target = resolvedExit.Value;
        }
        if (!IsHexInPlayableBounds(target))
        {
            NavigationStatus("Esse ponto fica fora dos limites do mapa.");
            return new(RouteStatus.OutsideGrid, Array.Empty<int>());
        }
        HexRoute route = _walker!.Moving && !WalkWaitsForOpeningDoor()
            ? _walker.RedirectTo(target, outsideBounds)
            : _walker.WalkTo(target, outsideBounds);
        if (route.Status == RouteStatus.Ready)
        {
            // Only clear same-exit arrival suppression when the player explicitly clicks INSIDE that exit zone
            // (so walking AWAY from an arrival exit across its other grey hexes does not bounce them back!).
            if (_suppressAutoExitDestMap != int.MinValue
                && TryResolveExitZoneAtHex(target, out _, out int targetDest)
                && targetDest == _suppressAutoExitDestMap)
            {
                _suppressAutoExitHex = -1;
                _suppressAutoExitDestMap = int.MinValue;
            }
            else if (_suppressAutoExitHex >= 0 && _walker.CurrentHex != _suppressAutoExitHex)
            {
                _suppressAutoExitHex = -1;
            }
            SetPlayerRunning(preserveRun);
        }
        else if (route.Status == RouteStatus.AlreadyThere)
        {
            SetPlayerRunning(false);
            ClearRouteVisual();
            // If player explicitly clicked the exit hex they are already standing on, allow immediate use.
            if (!_checkingNavigation && !_inReadabilityWalk && !InCombat && !InspectorOpen
                && TryResolveExitZoneAtHex(target, out int stayExitAnchor, out _)
                && _campaign!.InspectExitAt(_elevation, stayExitAnchor, false).Status is ExitStatus.Ready or ExitStatus.WorldMap)
            {
                _suppressAutoExitHex = -1;
                _suppressAutoExitDestMap = int.MinValue;
                UseExitFromZone(stayExitAnchor);
                return route;
            }
        }
        string message = route.Status switch
        {
            RouteStatus.Ready => $"Caminhando até hex {target} · {route.Tiles.Length - 1} passos",
            RouteStatus.AlreadyThere => $"O marcador já está no hex {target}.",
            RouteStatus.Blocked => $"Hex {target} bloqueado · {BlockerLabel(target)}",
            RouteStatus.Unreachable => "Sem caminho com as portas e bloqueadores atuais.",
            RouteStatus.Busy => "Aguarde o percurso terminar ou use Parar.",
            _ => "Esse ponto fica fora da malha do mapa."
        };
        NavigationStatus(message);
        if (route.Status == RouteStatus.Ready) DrawRoute(route.Tiles);
        RefreshDoorAction();
        return route;
    }

    private string BlockerLabel(int hex)
    {
        HexBlocker? blocker = _navigation?.BlockersAt(hex).FirstOrDefault();
        if (blocker == null) return "objeto de origem";
        string kind = blocker.IsDoor ? "porta" : blocker.FidType switch { 1 => "criatura", 3 => "parede", _ => "cenário" };
        return $"{kind}, ID {blocker.Id}";
    }

    private void DrawRoute(int[] tiles)
    {
        if (_layout == null || _routeVisual == null) return;
        _committedRoute = (int[])tiles.Clone();
        using var mesh = CreateRouteMesh(tiles, .16f);
        _routeVisual.Mesh = mesh; _routeVisual.Visible = _walkMode;
        RefreshFrameRouteAction();
    }
    private ImmediateMesh CreateRouteMesh(int[] tiles, float height)
    {
        var mesh = new ImmediateMesh(); mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        for (int i = 1; i < tiles.Length; i++)
        {
            Vector3 start = Point(FalloutGrid.HexCenter(tiles[i - 1]) - _layout!.Origin, height);
            Vector3 end = Point(FalloutGrid.HexCenter(tiles[i]) - _layout.Origin, height);
            Vector3 direction = (end - start).Normalized(), side = new Vector3(-direction.Z, 0, direction.X) * .06f;
            mesh.SurfaceAddVertex(start - side); mesh.SurfaceAddVertex(start + side); mesh.SurfaceAddVertex(end + side);
            mesh.SurfaceAddVertex(start - side); mesh.SurfaceAddVertex(end + side); mesh.SurfaceAddVertex(end - side);
        }
        mesh.SurfaceEnd(); return mesh;
    }

    // Grounded locomotion speeds matching FO4 human animation stride lengths (HexWalker base is 5.0 hex/s):
    //   Walk  = 2.15 hex/s (0.43x base) -> matches Walk_Unarmed/Walk_Spear (1.130 m/s natural) at 1.90x SpeedScale (zero slide)
    //   Run   = 3.80 hex/s (0.76x base, 1.77x walk) -> matches RunForward (4.094 m/s natural) at 0.93x SpeedScale (zero slide)
    //   Sneak = 1.10 hex/s (0.22x base) -> matches Walk_Sneak (0.580 m/s natural) at 1.90x SpeedScale (zero slide)
    private const double PlayerWalkAdvanceScale = 0.43;
    private const double PlayerRunAdvanceScale = 0.76;
    private const double PlayerSneakAdvanceScale = 0.22;

    private double CurrentPlayerAdvanceScale()
    {
        if (PlayerRunning) return PlayerRunAdvanceScale;
        if (_campaign?.Sneaking == true && !InCombat && !PlayerInCombatStance) return PlayerSneakAdvanceScale;
        return PlayerWalkAdvanceScale;
    }

    private bool TryResolveExitZoneAtHex(int hex, out int anchorHex, out int destMap)
    {
        if (_navigation != null && _navigation.IsExit(hex))
        {
            anchorHex = hex;
            destMap = _exitZoneMap != null && _exitZoneMap.TryGetZone(hex, out var z) ? z.DestinationMap : int.MaxValue;
            return true;
        }
        if (_exitZoneMap != null && _exitZoneMap.TryGetZone(hex, out ExitZoneMap.ExitZoneEntry zone))
        {
            anchorHex = zone.AnchorHex;
            destMap = zone.DestinationMap;
            return true;
        }
        anchorHex = -1;
        destMap = int.MinValue;
        return false;
    }

    private bool IsAutoExitSuppressedAt(int hex, int destMap) =>
        hex == _suppressAutoExitHex || (_suppressAutoExitDestMap != int.MinValue && destMap == _suppressAutoExitDestMap);

    private void AdvanceWalker(double delta)
    {
        if (_walker == null || _checkingNavigation || !_walker.Moving || WalkWaitsForOpeningDoor()) return;
        bool stopping = _walker.StopRequested;
        _walker.Advance(delta * CurrentPlayerAdvanceScale());
        bool allowAutoExit = !_checkingNavigation && !_inReadabilityWalk && !InCombat && !InspectorOpen;
        if (UpdateWalkerPosition(triggerImmediateExit: allowAutoExit)) return;
        if (!_walker.Moving)
        {
            SetPlayerRunning(false);
            ClearRouteVisual();
            if (_navigationStale) RebuildWalkerNavigation(); else RefreshReachability();
            if (_selected?.Kind == PreviewKind.Door) SelectObject(_selected);
            RefreshDoorAction();
            if (allowAutoExit && TryResolveExitZoneAtHex(_walker.CurrentHex, out int exitAnchor, out int exitDest)
                && !IsAutoExitSuppressedAt(_walker.CurrentHex, exitDest)
                && _campaign!.InspectExitAt(_elevation, exitAnchor, false).Status is ExitStatus.Ready or ExitStatus.WorldMap)
            {
                UseExitFromZone(exitAnchor);
                return;
            }
            bool onExitZone = _navigation!.IsExit(_walker.CurrentHex) || _exitZoneMap?.ContainsHex(_walker.CurrentHex) == true;
            NavigationStatus(onExitZone
                ? ExitHint(CurrentExit())
                : stopping ? $"Caminhada interrompida no hex {_walker.CurrentHex} · escolha outro destino"
                : $"Chegou ao hex {_walker.CurrentHex} · clique em outro destino");
        }
    }
    private bool UpdateWalkerPosition(bool triggerImmediateExit = false)
    {
        if (_walker != null && _travel != null && _elevation == _travel.Location.Elevation)
        {
            bool followsOnWalk = _travel.Location.Map is PrologueWorldMap.Downtown or PrologueWorldMap.Mall or PrologueWorldMap.ToxicCaves;
            bool hasEscort = _campaign?.SmileyEscort != null && _travel.Location.Map == PrologueWorldMap.ToxicCaves;
            int[] entered = _walker.TakeEntered();
            int[] ahead = hasEscort ? _walker.RemainingRoute : Array.Empty<int>();
            // Each hex entered runs its spatial scripts (CE after every step); a noticed trap halts the walk there.
            for (int step = 0; step < entered.Length; step++)
            {
                int hex = entered[step];
                if (_walker == null || _travel == null || hex == _travel.Location.Hex) continue;
                if (hasEscort) _travel.MoveTo(hex, entered.Skip(step + 1).Concat(ahead));
                else _travel.MoveTo(hex);
                if (StepOnGoo()) return true;
                StepOnTrigger();
                if (followsOnWalk) StartCritterRuns();
                if (OpenToxicElevatorAt(hex)) return true;
                if (StepOnTraps(hex)) break;
                StepSmoke();
                // Original Fallout 2 behavior: stepping onto ANY hex inside the painted exit grid zone (anchor OR
                // non-anchor hex inside the grey/brown strip) immediately halts walking and transitions maps!
                if (triggerImmediateExit && TryResolveExitZoneAtHex(hex, out int exitAnchor, out int exitDest)
                    && !IsAutoExitSuppressedAt(hex, exitDest))
                {
                    ExitOption stepExit = _campaign!.InspectExitAt(_elevation, exitAnchor, false);
                    if (stepExit.Status is ExitStatus.Ready or ExitStatus.WorldMap)
                    {
                        _walker.Halt(hex);
                        SetPlayerRunning(false);
                        ClearRouteVisual();
                        if (_walkerNode != null && _layout != null)
                        {
                            GroundPoint exitLocal = _walker.Position - _layout.Origin;
                            _walkerNode.Position = Point(exitLocal, SampleWalkableGroundY(exitLocal));
                        }
                        UseExitFromZone(exitAnchor);
                        return true;
                    }
                }
            }
            if (_walker != null && _travel != null && _elevation == _travel.Location.Elevation && _travel.Location.Hex != _walker.CurrentHex)
            {
                _travel.MoveTo(_walker.CurrentHex, ahead);
                if (StepOnGoo()) return true;
                StepOnTrigger();
                if (followsOnWalk) StartCritterRuns();
                if (OpenToxicElevatorAt(_walker.CurrentHex)) return true;
            }
            if (_walker != null)
            {
                if (_suppressAutoExitHex >= 0 && _walker.CurrentHex != _suppressAutoExitHex) _suppressAutoExitHex = -1;
                if (_suppressAutoExitDestMap != int.MinValue
                    && (!TryResolveExitZoneAtHex(_walker.CurrentHex, out _, out int curDest) || curDest != _suppressAutoExitDestMap))
                    _suppressAutoExitDestMap = int.MinValue;
            }
        }
        if (_walkerNode != null && _walker != null && _layout != null)
        {
            GroundPoint walkLocal = _walker.Position - _layout.Origin;
            _walkerNode.Position = Point(walkLocal, SampleWalkableGroundY(walkLocal));
        }
        RefreshNpcRouteView();
        RefreshTempleVillageGuidance();
        return false;
    }

    private string NavigationDetails(PreviewObject obj)
    {
        if (_navigation == null) return "";
        bool blocks = _navigation.BlockersAt(obj.Source.Header.Tile).Any(b => b.Key == obj.Source.Key);
        string text = $"\n\nBloqueio por este objeto: {(blocks ? "sim" : "não")}\nTipo FID: {(obj.Source.Header.Fid >> 24) & 15}";
        if (obj.Kind == PreviewKind.Door && _doors?.Get(obj.Source.Key) is { } door)
            text = $"\n\nPorta na prévia: {(door.IsOpen ? "aberta" : "fechada")}\nTrancada: {(door.IsLocked ? "sim" : "não")} · Emperrada: {(door.IsJammed ? "sim" : "não")}\n{DoorHint(DoorStatus(obj.Source.Key))}\nFonte preservada: {((obj.Source.State["openFlags"] & 1) != 0 ? "aberta" : "fechada")}" + text;
        return text;
    }

    private async Task CheckNavigation()
    {
        _checkingNavigation = true;
        try
        {
            bool isRpu = _map?.Source.Sha256 == TempleBarrierEffectProposal.RpuMapHash;
            int expectedReachable = isRpu ? 527 : 540;
            int expectedBlocked = isRpu ? 1241 : 1206;
            if (_navigation == null || _walker == null || _layout == null || _reachable?.Count != expectedReachable
                || _navigation.BlockedHexCount != expectedBlocked || _navigation.DoorFlagDisagreements != 0)
                throw new InvalidDataException($"Original elevation 0 navigation snapshot mismatch: reachable={_reachable?.Count}, blocked={_navigation?.BlockedHexCount}, doorFlags={_navigation?.DoorFlagDisagreements}.");
            using var modeKey = new InputEventKey { Pressed = true, PhysicalKeycode = Key.M };
            _UnhandledInput(modeKey);
            if (!_walkMode || !_navigationOverlay!.Visible) throw new InvalidDataException("Walk mode input failed.");
            if (RequestWalk(24308).Status != RouteStatus.Blocked) throw new InvalidDataException("Closed door was traversable.");
            // Display filters must not change movement rules.
            _hud.Filters["wall"] = false; _hud.Filters["critter"] = false; ApplyFilters();
            if (_navigation.ReachableFrom(28906).Count != expectedReachable) throw new InvalidDataException("Visual filters changed passability.");
            _hud.Filters["wall"] = true; _hud.Filters["critter"] = true; ApplyFilters();
            Vector2 target = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(24508) - _layout.Origin, 0));
            WalkAtScreen(target);
            if (!_walker.Moving) throw new InvalidDataException("Projected floor click did not start walking.");
            int steps = 0, previous = _walker.CurrentHex;
            while (_walker.Moving)
            {
                _walker.Advance(.2); UpdateWalkerPosition();
                int next = _walker.CurrentHex;
                if (!_navigation.Walkable(next) || !Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(previous, d) == next))
                    throw new InvalidDataException("Marker skipped a hex or crossed a blocker.");
                previous = next;
                if (++steps > 100) throw new InvalidDataException("Marker failed to finish the route.");
            }
            if (steps != 23 || _walker.CurrentHex != 24508 || _walkerNode!.Position.DistanceTo(Point(FalloutGrid.HexCenter(24508) - _layout.Origin, 0)) > .0001f)
                throw new InvalidDataException("Door approach route or final marker position mismatch.");
            _focus = _walkerNode.Position / 2; _camera.Size = 36; UpdateCamera();
            NavigationStatus("Percurso validado: 23 passos · porta fechada preservada");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "navigation.png"));
            ResetWalker();
            HexRoute exitRoute = RequestWalk(31306);
            if (exitRoute.Status != RouteStatus.Ready || exitRoute.Tiles.Length != 13) throw new InvalidDataException("Exit route mismatch.");
            _walker!.Advance(10); UpdateWalkerPosition();
            if (!_navigation.IsExit(_walker.CurrentHex) || _walker.CurrentHex != 31306
                || _walker.WalkTo(28906).Status != RouteStatus.Unreachable) throw new InvalidDataException("Exit was not a terminal endpoint.");
            ChangeElevation(1);
            if (_walker != null || _walkMode) throw new InvalidDataException("Movement leaked into an unsupported elevation.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GoToEntry();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_walker!.CurrentHex != 31306) throw new InvalidDataException("Inspection moved the actor away from its exit.");
            ResetWalker();
            int frameTarget = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(28906, d)!.Value)
                .First(t => _navigation!.Walkable(t) && !_navigation.IsExit(t));
            RequestWalk(frameTarget);
            _checkingNavigation = false;
            using var timer = GetTree().CreateTimer(.75);
            await ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
            _checkingNavigation = true;
            if (_walker!.Moving || _walker.CurrentHex != frameTarget) throw new InvalidDataException("Frame-driven animation did not finish.");
            ResetWalker();
            MapLayoutWriter.Verify(_map!);
            GD.Print("NAVIGATION_TEST_OK: 1206 blocked hexes; 540 reachable; 23-step door approach; 12-step exit; camera picking, frame-driven movement, marker positions, filters, resets and source bytes verified.");
        }
        finally { _checkingNavigation = false; }
    }
}
