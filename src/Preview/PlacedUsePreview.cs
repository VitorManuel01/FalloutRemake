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
    private const string PlasticExplosiveGlbPath = "res://Assets/Props/Explosives/PlasticExplosive.glb";

    private sealed class PlacedExplosiveVisual
    {
        public required Node3D Root { get; init; }
        public StandardMaterial3D? LedMaterial { get; init; }
        public OmniLight3D? LedLight { get; init; }
        public int RemainingTicks { get; set; }
        public int LastTickedSecond { get; set; } = int.MaxValue;
    }

    private Node3D? _placedUseLayer;
    private readonly Dictionary<Guid, Node3D> _placedUseNodes = new();
    private readonly Dictionary<Guid, PlacedExplosiveVisual> _placedUseVisuals = new();
    private PackedScene? _placedExplosiveScene;
    private bool _placedExplosiveSceneLoaded;
    private BoxMesh? _placedUseMesh;
    private StandardMaterial3D? _placedUseMaterial;
    private bool _explosiveRehearsalMode;
    private float _placedExplosiveBlinkTime;

    private PackedScene? EnsurePlacedExplosiveScene()
    {
        if (!_placedExplosiveSceneLoaded)
        {
            _placedExplosiveSceneLoaded = true;
            if (ResourceLoader.Exists(PlasticExplosiveGlbPath))
                _placedExplosiveScene = ResourceLoader.Load<PackedScene>(PlasticExplosiveGlbPath);
        }
        return _placedExplosiveScene;
    }

    // Runtime GUIDs have their own layer: never register them as imported MAP roots or navigation bodies.
    // Reconcile in place so real-time countdown ticks never destroy and recreate the 3D GLB model.
    private void RefreshPlacedUses()
    {
        if (_campaign == null || _layout == null)
        {
            if (_placedUseLayer != null && IsInstanceValid(_placedUseLayer))
            {
                _world.RemoveChild(_placedUseLayer);
                _placedUseLayer.QueueFree();
            }
            _placedUseLayer = null;
            _placedUseNodes.Clear();
            _placedUseVisuals.Clear();
            return;
        }

        if (_placedUseLayer == null || !IsInstanceValid(_placedUseLayer) || _placedUseLayer.GetParent() != _world)
        {
            _placedUseLayer = new Node3D { Name = "PlacedUses" };
            _world.AddChild(_placedUseLayer);
            _placedUseNodes.Clear();
            _placedUseVisuals.Clear();
        }

        var activeUses = _campaign.ItemUses
            .Where(u => u.Allocation.Phase == ItemUsePhase.Placed
                && u.Allocation.Placement.Map == _campaign.CurrentMap
                && u.Allocation.Placement.Elevation == _elevation)
            .ToArray();
        var activeIds = activeUses.Select(u => u.Allocation.Id).ToHashSet();

        foreach (Guid staleId in _placedUseNodes.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        {
            if (_placedUseNodes.Remove(staleId, out Node3D? staleNode) && IsInstanceValid(staleNode))
                staleNode.QueueFree();
            _placedUseVisuals.Remove(staleId);
        }

        foreach (WorldItemUse worldUse in activeUses)
        {
            ItemUseAllocation use = worldUse.Allocation;
            ExplosiveProfile profile = _campaign.ProfileForExplosive(worldUse) ?? throw new InvalidDataException("Explosive source is unavailable.");
            Vector3 pos = Point(FalloutGrid.HexCenter(use.Placement.Hex) - _layout.Origin, .08f);
            if (_placedUseVisuals.TryGetValue(use.Id, out PlacedExplosiveVisual? existing) && IsInstanceValid(existing.Root))
            {
                existing.Root.Position = pos;
                existing.Root.SetMeta("active_pid", profile.ActivePid);
                existing.Root.SetMeta("remaining_ticks", use.RemainingTicks);
                existing.RemainingTicks = use.RemainingTicks;
                continue;
            }

            var node = new Node3D { Name = "Use_" + use.Id.ToString("N"), Position = pos };
            node.SetMeta("use_id", use.Id.ToString("D"));
            node.SetMeta("origin_map", worldUse.SourceMap);
            node.SetMeta("owner_key", use.OwnerKey);
            node.SetMeta("item_key", use.ItemKey);
            node.SetMeta("active_pid", profile.ActivePid);
            node.SetMeta("remaining_ticks", use.RemainingTicks);

            (StandardMaterial3D? ledMat, OmniLight3D? ledLight) = AttachPlasticExplosiveModel(node);
            _placedUseLayer.AddChild(node);
            _placedUseNodes[use.Id] = node;
            int initialSeconds = (use.RemainingTicks + ExplosiveTimer.TicksPerSecond - 1) / ExplosiveTimer.TicksPerSecond;
            _placedUseVisuals[use.Id] = new PlacedExplosiveVisual
            {
                Root = node,
                LedMaterial = ledMat,
                LedLight = ledLight,
                RemainingTicks = use.RemainingTicks,
                LastTickedSecond = initialSeconds
            };
        }

        ApplyPlacedUseFilter();
        UpdatePlacedExplosiveVisuals(0.0);
        RefreshUseClock();
    }

    private (StandardMaterial3D? LedMaterial, OmniLight3D? LedLight) AttachPlasticExplosiveModel(Node3D parent)
    {
        if (EnsurePlacedExplosiveScene() is { } scene && scene.Instantiate() is Node3D model)
        {
            model.Name = "PlasticExplosiveModel";
            // Parent node sits at Y = 0.08 to preserve verified transform invariants; offset model down so its base rests flush on Y = 0.
            model.Position = new Vector3(0f, -0.08f, 0f);
            model.RotationDegrees = new Vector3(0f, 18f, 0f);

            // Strip any physics bodies imported with the scene so placed uses never interfere with navigation or ray picking.
            foreach (Node col in model.FindChildren("*", nameof(CollisionObject3D), true, false))
                col.QueueFree();

            StandardMaterial3D? ledMat = null;
            Vector3 ledAnchor = new(0f, 0.24f, 0f);

            foreach (MeshInstance3D mesh in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            {
                bool isLed = mesh.Name.ToString().Contains("Led", StringComparison.OrdinalIgnoreCase)
                    || mesh.Name.ToString().Contains("Light", StringComparison.OrdinalIgnoreCase);
                if (isLed)
                {
                    ledMat = new StandardMaterial3D
                    {
                        AlbedoColor = new Color(0.95f, 0.12f, 0.06f),
                        Roughness = 0.2f,
                        EmissionEnabled = true,
                        Emission = new Color(1.0f, 0.14f, 0.05f),
                        EmissionEnergyMultiplier = 3.2f
                    };
                    mesh.MaterialOverride = ledMat;
                    mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    Aabb box = mesh.GetAabb();
                    if (box.Size.LengthSquared() > 0.00001f)
                        ledAnchor = box.GetCenter() + new Vector3(0f, 0.06f, 0f);
                }
                else
                {
                    mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
                }
            }

            var ledLight = new OmniLight3D
            {
                Name = "ExplosiveLedGlow",
                Position = ledAnchor,
                LightColor = new Color(1.0f, 0.18f, 0.06f),
                LightEnergy = 0.25f,
                OmniRange = 1.65f,
                OmniAttenuation = 1.6f,
                ShadowEnabled = false
            };
            model.AddChild(ledLight);
            parent.AddChild(model);
            return (ledMat, ledLight);
        }

        // Safe fallback only if the GLB asset is unavailable in a stripped test environment.
        _placedUseMesh ??= _resources.Own(new BoxMesh { Size = new Vector3(.46f, .16f, .34f) });
        _placedUseMaterial ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color("efb75c"), Roughness = .85f });
        parent.AddChild(new MeshInstance3D { Mesh = _placedUseMesh, MaterialOverride = _placedUseMaterial });
        return (null, null);
    }

    private void UpdatePlacedExplosiveVisuals(double delta)
    {
        if (_placedUseVisuals.Count == 0) return;
        _placedExplosiveBlinkTime += (float)Math.Max(0.0, delta);

        foreach (PlacedExplosiveVisual visual in _placedUseVisuals.Values)
        {
            if (!IsInstanceValid(visual.Root)) continue;
            float pulse;
            if (_explosiveRehearsalMode || visual.RemainingTicks == 0)
            {
                pulse = 0.65f;
            }
            else
            {
                float hz = visual.RemainingTicks <= 20 ? 5.8f
                    : visual.RemainingTicks <= 50 ? 2.6f
                    : 1.2f;
                float wave = 0.5f + 0.5f * MathF.Sin(_placedExplosiveBlinkTime * MathF.Tau * hz);
                pulse = MathF.Pow(wave, 2.2f);

                // Play subtle final-countdown mechanical tick on 3, 2, 1 seconds in live gameplay.
                if (!_test && !_checkingNavigation && delta > 0.0)
                {
                    int sec = (visual.RemainingTicks + ExplosiveTimer.TicksPerSecond - 1) / ExplosiveTimer.TicksPerSecond;
                    if (sec is >= 1 and <= 3 && sec < visual.LastTickedSecond)
                    {
                        visual.LastTickedSecond = sec;
                        PlayExplosiveTickSfx();
                    }
                }
            }

            if (visual.LedMaterial != null)
                visual.LedMaterial.EmissionEnergyMultiplier = 0.35f + pulse * 5.2f;
            if (visual.LedLight != null && IsInstanceValid(visual.LedLight))
                visual.LedLight.LightEnergy = 0.04f + pulse * 0.44f;
        }
    }

    private void ApplyPlacedUseFilter()
    {
        foreach (Node3D node in _placedUseNodes.Values) node.Visible = _hud.Filters["scenery"];
    }

    private async Task CheckPlacedUsePreview()
    {
        _checkingNavigation = true;
        _explosiveRehearsalMode = true;
        bool scenery = _hud.Filters["scenery"];
        bool grid = _showNavigationGrid;
        bool fo4Sounds = Fo4CombatSoundsOn;
        try
        {
            ResetWalker(); ToggleWalkMode();
            void Walk(int hex) { RequestWalk(hex); CompleteReadabilityWalk(); if (_walker!.CurrentHex != hex) throw new InvalidDataException("Explosive preview audit walk failed."); }
            int Approach(MapObject obj) => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(obj.Header.Tile, d)).Append(obj.Header.Tile)
                .Where(t => t.HasValue && _reachable!.Distance(t.Value) >= 0 && !_navigation!.IsExit(t.Value)).Select(t => t!.Value)
                .OrderBy(t => _reachable!.Distance(t)).ThenBy(t => t).First();
            foreach (int offset in new[] { FirstDoorOffset, LockedDoorOffset })
            {
                var door = _layout!.Objects.Single(o => o.Source.Offset == offset).Source; Walk(Approach(door));
                if (offset == LockedDoorOffset && _doors!.UseLockpick(door.Key, _walker!.CurrentHex, 0, false, _ => SkillRollOutcome.Success).ExperienceAwarded != 25)
                    throw new InvalidDataException("Explosive preview audit controlled lockpick failed.");
                if (UseDoor(door.Key) != DoorUseStatus.Ready) throw new InvalidDataException("Explosive preview audit door failed.");
            }
            int exit = _layout!.Objects.Where(o => o.Kind == PreviewKind.Exit && o.Source.State.GetValueOrDefault("destinationMap", -1) == 3
                && o.Source.State.GetValueOrDefault("destinationElevation", -1) == 1 && _reachable!.Distance(o.Source.Header.Tile) >= 0)
                .Select(o => o.Source.Header.Tile).OrderBy(t => _reachable!.Distance(t)).ThenBy(t => t).First();
            Walk(exit); UseExit();
            if (_campaign!.Location.Elevation != 1) throw new InvalidDataException("Explosive preview audit elevation failed.");
            MapObject owner = _campaign!.Current.Items.Containers.Single(o => o.Header.Id == 358 && _campaign.Current.Items.Contents(o.Key).Any(i => i.Source.Header.Pid == 85));
            MapObject item = _campaign.Current.Items.Contents(owner.Key).Single(i => i.Source.Header.Id == 364 && i.Source.Header.Pid == 85).Source;
            Walk(Approach(owner));
            if (_campaign.TakeItem(owner.Key, item.Key, 1, false) != ItemTakeStatus.Ready) throw new InvalidDataException("Explosive preview audit original collection failed.");
            SetNavigationGrid(false);
            await CheckBarrierPlacementGuidance();
            int placement = Enumerable.Range(1, 39999).Where(t => _reachable!.Distance(t) >= 0 && !_navigation!.IsExit(t) && FalloutGrid.Distance(t, 14322) <= 3)
                .OrderBy(t => FalloutGrid.Distance(t, 14322)).ThenBy(t => _reachable!.Distance(t)).ThenBy(t => t).First();
            Walk(placement);
            SetNavigationGrid(false);
            await CheckExplosivePreparation(owner, item);
            var plan = ExplosiveUseProposal.Create(_campaign, _campaign.CollectedItems.Single(), 60, SkillRollOutcome.Success, false).Plan!;
            int roots = _lookup.Count, reach = _reachable!.Count; ActorLocation actor = _campaign.Location;
            if (_campaign.CommitExplosiveUse(plan, false).Status != ExplosiveCommitStatus.Ready) throw new InvalidDataException("Placed-use fixture commit failed.");
            RefreshPlacedUses();
            Node3D node = _placedUseNodes.Single().Value;
            Vector3 expected = Point(FalloutGrid.HexCenter(actor.Hex) - _layout!.Origin, .08f);
            bool hasRealGlb = node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Any(m => m.Mesh is not BoxMesh);
            bool hasFloatingLabel = node.FindChildren("*", nameof(Label3D), true, false).Count > 0;
            if (_placedUseNodes.Single().Key != plan.Id || node.Position.DistanceTo(expected) > .001f || node.HasMeta("source_id") || node.HasMeta("source_key")
                || node.GetMeta("use_id").AsString() != plan.Id.ToString("D") || node.GetMeta("item_key").AsString() != item.Key
                || node.GetMeta("origin_map").AsInt32() != 3 || node.FindChildren("*", nameof(CollisionObject3D), true, false).Count > 0
                || !hasRealGlb || hasFloatingLabel
                || _lookup.Count != roots || _bodies.Count != roots || _reachable.Count != reach)
                throw new InvalidDataException($"Placed-use visual invariant failed (realGlb={hasRealGlb}, floatingLabel={hasFloatingLabel}).");
            _hud.Filters["scenery"] = false; ApplyFilters();
            if (node.Visible) throw new InvalidDataException("Placed-use scenery filter failed.");
            _hud.Filters["scenery"] = true; ApplyFilters();
            if (!node.Visible) throw new InvalidDataException("Placed-use filter did not restore visibility.");
            _campaign.AdvanceUseTime(175); RefreshPlacedUses();
            if (_placedUseNodes.Single().Value.GetMeta("remaining_ticks").AsInt32() != 425
                || _placedUseNodes.Single().Value.FindChildren("*", nameof(Label3D), true, false).Count != 0)
                throw new InvalidDataException("Placed-use partial timer metadata or zero-floating-label check failed.");
            SaveCheckpoint(); ResetWalker();
            if (_placedUseNodes.Count != 0) throw new InvalidDataException("Reset retained placed visuals.");
            LoadCheckpoint();
            if (_placedUseNodes.Count != 1 || !_placedUseNodes.ContainsKey(plan.Id) || _campaign.ItemUses.Single().Allocation.RemainingTicks != 425)
                throw new InvalidDataException("Checkpoint did not recreate the same placed GUID and partial timer.");
            ChangeElevation(0);
            if (_placedUseNodes.Count != 0 || _campaign.Location != actor) throw new InvalidDataException("Placed visual crossed inspection elevations or moved the actor.");
            ChangeElevation(1);
            if (_placedUseNodes.Count != 1) throw new InvalidDataException("Placed visual duplicated after elevation round trip.");
            _focus = expected; _camera.Size = 18; UpdateCamera();
            _hud.Status("Explosivo plástico posicionado · modelo 3D real · sem texto flutuante");
            if (_capture != null)
            {
                await Capture(Path.ChangeExtension(_capture, "placed-use.png"));
                _camera.Size = 8; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "placed-use-close.png"));
                _camera.Size = 18; UpdateCamera();
            }
            if (_campaign.AdvanceUseTime(425).Due.Single().Allocation.Id != plan.Id) throw new InvalidDataException("Placed fixture deadline failed.");
            RefreshPlacedUses();
            if (_placedUseNodes.Single().Value.GetMeta("remaining_ticks").AsInt32() != 0
                || _placedUseNodes.Single().Value.FindChildren("*", nameof(Label3D), true, false).Count != 0)
                throw new InvalidDataException("Due use disappeared before explicit resolution or showed floating text.");
            var replacement = new PrototypeCatalog(new ResourceCatalog(new GameData(_directory!).Read)).Get(TempleBarrierEffectProposal.ReplacementPid);
            var effect = TempleBarrierEffectProposal.Create(_campaign, plan.Id, replacement);
            var projected = TempleBarrierProjection.Create(_campaign, effect.Plan, replacement, Guid.NewGuid());
            if (effect.Status != BarrierEffectStatus.Ready || projected.Status != BarrierProjectionStatus.Ready
                || projected.Projection!.Navigation.ReachableFrom(29097).Count != (IsRpu ? 1350 : 1258) || _navigation!.Walkable(14322)
                || _campaign.Current.Items.Balance(owner.Key, item.Key) != new ItemBalance(1, 0, 0, 1, 0))
                throw new InvalidDataException("Explosive preview audit lost source ownership or changed the live barrier.");
            SelectObject(_layout!.Objects.Single(o => o.Source.Key == effect.Plan!.TargetKey));
            NavigationStatus($"Barreira no alcance · alternativa: {(IsRpu ? "1.350" : "1.258")} hexes · nenhum efeito aplicado");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "barrier-proposal.png"));
            await CheckAppliedBarrierPreview(effect.Plan!, roots, owner.Key, item.Key);
            foreach (WorldArea area in _campaign.Areas) MapLayoutWriter.Verify(area.Map);
            GD.Print("TEMPLE_EXPLOSIVE_PREVIEW_AUDIT_OK: actual walk, controlled lockpick, real explosive collection, partial checkpoint, due target and read-only projection verified before the applied-effect audit; original source records retained, no general combat.");
            GD.Print("PLACED_USE_PREVIEW_OK: real FO4 PlasticExplosive.glb on pot 358/item 364; zero floating Label3D; GUID/transform, identity separation, nonblocking geometry, filter, timer, checkpoint, elevation isolation and consumed visual removal through validated barrier effect.");

            // Live mode check #1 (Traps Success -> full 10s = 100 ticks):
            // equip Plastic Explosives -> HUD USAR -> SET TIMER 0:10 -> FO4 arm SFX -> ALT gold outline -> world clock 100 ticks -> automatic detonation + 3D explosion VFX + FO4 boom/rubble SFX!
            _explosiveRehearsalMode = false;
            Fo4CombatSoundsOn = true;
            ResetWalker();
            _campaign.Current.Travel.Arrive(new(3, 1, placement, 0));
            ChangeElevation(1);
            _campaign.Current.Items.Restore(new[] { new TakenItem(owner.Key, item.Key, 1) });
            ulong successSeed = 1;
            while (new Runtime.Combat.SeededCombatRandom(successSeed).Between(1, 100) > _campaign.Sheet.Skill(CharacterSkill.Traps)) successSeed++;
            _combatSeed = successSeed;
            _sfxPlayer.ClearRecent();
            CarriedItem liveExplosive = _campaign.Carried.Single(c => c.Source.Key == item.Key);
            if (_campaign.Wield(liveExplosive, Hand.Left, false) != HandStatus.Ready || !_campaign.HoldsUsableItem(Hand.Left))
                throw new InvalidDataException("Could not wield Plastic Explosives in the left hand.");
            RefreshModularHud();
            if (((Label)_hud.Modular.FindChild("HudAttackName", true, false)).Text != "USAR")
                throw new InvalidDataException("HUD attack panel did not display USAR for equipped Plastic Explosives.");
            ((BaseButton)_hud.Modular.FindChild("HudSwapHand", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            if (_explosivePreparation?.Visible != true || _explosivePreparation.FindChild("ExplosiveTimerCanvas", true, false) == null)
                throw new InvalidDataException("Clicking the HUD attack panel with Plastic Explosives equipped did not open SET TIMER.");
            for (int i = 0; i < 5; i++)
                ((BaseButton)_explosivePreparation.FindChild("TimerMinus", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            if (_explosivePreparation.SelectedSeconds != 10)
                throw new InvalidDataException($"SET TIMER minus buttons did not reach 10s (got {_explosivePreparation.SelectedSeconds}s).");
            ((BaseButton)_explosivePreparation.FindChild("TimerDoneAction", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            if (_placedUseNodes.Count != 1 || _campaign.Held(Hand.Left) != null
                || _campaign.ItemUses.Single().Allocation.RemainingTicks != 100
                || _placedUseNodes.Single().Value.FindChildren("*", nameof(Label3D), true, false).Count != 0)
                throw new InvalidDataException("Confirming SET TIMER (Traps success) did not place the 10s armed explosive without floating labels.");
            if (!_sfxPlayer.RecentSfx.Any(s => s.Path == Fo4CombatSounds.ExplosiveArmPath))
                throw new InvalidDataException("Arming Plastic Explosives did not trigger FO4 armed SFX.");
            RefreshInteractionHighlights(true);
            if (_interactionGold?.HighlightedIds.Any(id => id.StartsWith("use:", StringComparison.Ordinal)) != true)
                throw new InvalidDataException("Placed armed explosive was not highlighted in gold with ALT.");
            ClearInteractionHighlights();
            int safeHex = Enumerable.Range(1, 39999).First(t => _reachable!.Distance(t) >= 0 && !_navigation!.IsExit(t) && FalloutGrid.Distance(t, placement) >= 4);
            _campaign.Current.Travel.Arrive(new(3, 1, safeHex, 0));
            ApplyGameTime(50);
            if (_placedUseNodes.Count != 1 || _campaign.ItemUses.Single().Allocation.RemainingTicks != 50)
                throw new InvalidDataException("Real-time world clock did not advance the armed explosive timer to 50 ticks.");
            _sfxPlayer.ClearRecent();
            ApplyGameTime(50);
            if (_placedUseNodes.Count != 0 || _replacementNodes.Count != 1 || !_navigation!.Walkable(14322)
                || _campaign.Location.Elevation != 1 || _campaign.Location.Hex != safeHex
                || _replacementNodes.Single().Value.FindChildren("*", nameof(Label3D), true, false).Count != 0)
                throw new InvalidDataException("Armed explosive did not automatically detonate and open the Temple barrier cleanly.");
            if (_activeExplosions.Count == 0)
                throw new InvalidDataException("Detonation did not spawn the 3D explosion VFX sequence.");
            if (!_sfxPlayer.RecentSfx.Any(s => Fo4CombatSounds.ExplosiveDetonatePaths.Contains(s.Path))
                || !_sfxPlayer.RecentSfx.Any(s => s.Path == Fo4CombatSounds.ExplosiveRubblePath))
                throw new InvalidDataException($"Detonation did not play FO4 explosion + rubble SFX (recent=[{string.Join(",", _sfxPlayer.RecentSfx.Select(s => s.Path))}]).");
            if (_capture != null)
            {
                _focus = Point(FalloutGrid.HexCenter(placement) - _layout!.Origin, 0);
                _camera.Size = 18;
                UpdateCamera();
                UpdateExplosionVfx(0.18);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "explosion-live.png"));
            }

            // Live mode check #2 (Traps Failure -> Fallout 2 CE premature half timer: 10s -> 5s = 50 ticks + classic ACM fallback check):
            Fo4CombatSoundsOn = false;
            ResetWalker();
            _campaign.Current.Travel.Arrive(new(3, 1, placement, 0));
            ChangeElevation(1);
            _campaign.Current.Items.Restore(new[] { new TakenItem(owner.Key, item.Key, 1) });
            ulong failSeed = 1;
            while (new Runtime.Combat.SeededCombatRandom(failSeed).Between(1, 100) <= _campaign.Sheet.Skill(CharacterSkill.Traps)) failSeed++;
            _combatSeed = failSeed;
            CarriedItem failExplosive = _campaign.Carried.Single(c => c.Source.Key == item.Key);
            if (_campaign.Wield(failExplosive, Hand.Left, false) != HandStatus.Ready)
                throw new InvalidDataException("Could not wield Plastic Explosives for premature-timer check.");
            RefreshModularHud();
            ((BaseButton)_hud.Modular.FindChild("HudSwapHand", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            for (int i = 0; i < 5; i++)
                ((BaseButton)_explosivePreparation!.FindChild("TimerMinus", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            ((BaseButton)_explosivePreparation!.FindChild("TimerDoneAction", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            ItemUseAllocation prematureAlloc = _campaign.ItemUses.Single().Allocation;
            if (prematureAlloc.Schedule.SelectedSeconds != 10 || prematureAlloc.Schedule.Expiry != ExplosiveExpiry.Premature || prematureAlloc.RemainingTicks != 50)
                throw new InvalidDataException($"Traps failure did not follow Fallout 2 CE premature half-timer rule (got {prematureAlloc.RemainingTicks} ticks, {prematureAlloc.Schedule.Expiry}).");
            _campaign.Current.Travel.Arrive(new(3, 1, safeHex, 0));
            _sfxPlayer.ClearRecent();
            ApplyGameTime(50);
            if (_placedUseNodes.Count != 0 || _replacementNodes.Count != 1 || !_navigation!.Walkable(14322) || _activeExplosions.Count == 0)
                throw new InvalidDataException("Prematurely armed explosive did not detonate at 50 ticks (5s) with explosion VFX.");
            if (!_sfxPlayer.RecentSfx.Any(s => s.Path.StartsWith("sound/sfx/wh", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Classic audio mode did not play classic Fallout 2 explosion ACM (recent=[{string.Join(",", _sfxPlayer.RecentSfx.Select(s => s.Path))}]).");

            GD.Print("LIVE_EXPLOSIVE_HUD_CLOCK_OK: PlasticExplosive.glb + zero floating text + FO4/classic explosion SFX + 3D explosion VFX + canonical Traps timer (10s success / 5s premature failure) verified.");
            _combatSeed = null;
        }
        finally
        {
            _explosiveRehearsalMode = false;
            Fo4CombatSoundsOn = fo4Sounds;
            ClearExplosionVfx();
            _hud.Filters["scenery"] = scenery; ResetWalker(); SetNavigationGrid(grid); _checkingNavigation = false;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }
}
