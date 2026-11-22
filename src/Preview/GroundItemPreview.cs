using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    public sealed record ThrownGroundVisualState(int OriginHex, int TargetHex, int LandingHex, ThrownImpactKind Impact, string? ObstacleKey, int? ObstacleHex);
    public sealed record ThrownFlightTelemetry(bool Used3DSpear, Vector3 StartPos, Vector3 MidArcPos, Vector3 ImpactPos, Vector3 EndPos, ThrownImpactKind Impact, string RestingPose, int ArcSamples);

    private Node3D? _groundLayer;
    private Node3D? _flyingSpearLayer;
    private readonly List<Node3D> _groundNodes = new();
    private readonly Dictionary<(int Map, string ItemKey, int Hex), ThrownGroundVisualState> _thrownGroundVisuals = new();
    private ThrownFlightTelemetry? _lastThrownFlight;
    private BoxMesh? _groundMesh;
    private StandardMaterial3D? _groundMaterial;

    private static Aabb LocalSceneAabb(Node root, Transform3D? parent = null)
    {
        Transform3D current = parent ?? Transform3D.Identity;
        if (root is Node3D n && parent != null) current *= n.Transform;
        var total = default(Aabb);
        bool has = false;
        if (root is MeshInstance3D { Mesh: { } mesh })
        {
            total = current * mesh.GetAabb();
            has = true;
        }
        foreach (Node child in root.GetChildren())
        {
            Aabb childBox = LocalSceneAabb(child, current);
            if (childBox.Size.LengthSquared() > 0)
            {
                total = has ? total.Merge(childBox) : childBox;
                has = true;
            }
        }
        return total;
    }

    private Node3D? CreateWorldSpearModelInstance()
    {
        if (ActorScene(SpearModel) is not { } scene) return null;
        var spear = scene.Instantiate<Node3D>();
        var holder = new Node3D { Name = "Spear3DModel" };
        Aabb box = LocalSceneAabb(spear);
        Vector3 size = box.Size;
        if (!size.IsFinite() || size.LengthSquared() <= 1e-6f)
        {
            spear.QueueFree();
            holder.QueueFree();
            return null;
        }
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        float length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z;
        float scale = 1.55f / Math.Max(length, 0.01f);
        Basis toZ = axis == 2 ? Basis.Identity
            : axis == 0 ? new Basis(Vector3.Up, -Mathf.Pi / 2)
            : new Basis(Vector3.Right, Mathf.Pi / 2);
        spear.Transform = new Transform3D(toZ.Scaled(Vector3.One * scale), toZ * (-box.GetCenter() * scale));
        holder.AddChild(spear);
        return holder;
    }

    private Vector3 ThrowDirectionXZ(int originHex, int targetHex)
    {
        if (_layout == null || !HexNavigation.Valid(originHex) || !HexNavigation.Valid(targetHex) || originHex == targetHex)
            return new Vector3(0.8f, 0f, 0.6f).Normalized();
        GroundPoint a = FalloutGrid.HexCenter(originHex), b = FalloutGrid.HexCenter(targetHex);
        Vector3 d = new((float)(b.X - a.X), 0f, (float)(b.Z - a.Z));
        return d.LengthSquared() > 1e-6f ? d.Normalized() : new Vector3(0.8f, 0f, 0.6f).Normalized();
    }

    private static string ResolveRestingPose(ThrownImpactKind impact) => impact switch
    {
        ThrownImpactKind.ThinMetalWall => "embedded_metal",
        ThrownImpactKind.ThickStoneWall => "ricochet_stone_floor",
        _ => "ground_flat"
    };

    private Vector3 SpearEndWorldPosition(Vector3 groundPos, ThrownGroundVisualState? state)
    {
        ThrownImpactKind impact = state?.Impact ?? ThrownImpactKind.Ground;
        Vector3 dir = state != null ? ThrowDirectionXZ(state.OriginHex, state.ObstacleHex ?? state.TargetHex) : new Vector3(0.8f, 0f, 0.6f).Normalized();
        return impact switch
        {
            ThrownImpactKind.ThinMetalWall => groundPos + new Vector3(dir.X * 0.14f, 0.68f, dir.Z * 0.14f),
            ThrownImpactKind.ThickStoneWall => groundPos + new Vector3(-dir.X * 0.68f, 0f, -dir.Z * 0.68f),
            _ => groundPos
        };
    }

    private void RecordThrownGroundVisual(WeaponThrown thrown)
    {
        if (_campaign == null) return;
        foreach (var (sourceMap, item) in _campaign.GroundItems)
        {
            if (item.Place.Map == _campaign.CurrentMap && item.Place.Elevation == _elevation && item.Place.Hex == thrown.LandingHex
                && _campaign.GroundSource(sourceMap, item)?.Header.Pid == SpearPid)
            {
                _thrownGroundVisuals[(item.Place.Map, item.ItemKey, item.Place.Hex)] = new(
                    thrown.OriginHex, thrown.TargetHex, thrown.LandingHex, thrown.Impact, thrown.ObstacleKey, thrown.ObstacleHex);
            }
        }
    }

    private void SpawnThrownSpearFlight(WeaponThrown thrown, double releaseDelay)
    {
        if (_layout == null || _campaign == null) return;
        bool isSpear = thrown.WeaponPid == SpearPid || thrown.Weapon.Contains("lança", StringComparison.OrdinalIgnoreCase)
            || thrown.Weapon.Contains("spear", StringComparison.OrdinalIgnoreCase);
        Vector3 start = HexNavigation.Valid(thrown.OriginHex)
            ? Point(FalloutGrid.HexCenter(thrown.OriginHex) - _layout.Origin, 1.15f)
            : (_walkerNode?.GlobalPosition ?? Vector3.Zero) + Vector3.Up * 1.15f;
        int impactHex = thrown.ObstacleHex is int obs && HexNavigation.Valid(obs) ? obs : thrown.LandingHex;
        float impactHeight = thrown.Impact switch
        {
            ThrownImpactKind.CritterHit => 0.85f,
            ThrownImpactKind.ThinMetalWall => 0.74f,
            ThrownImpactKind.ThickStoneWall => 0.78f,
            ThrownImpactKind.SceneryObstacle => 0.55f,
            _ => 0.08f
        };
        Vector3 dir = ThrowDirectionXZ(thrown.OriginHex, impactHex != 0 ? impactHex : thrown.TargetHex);
        Vector3 groundPos = Point(FalloutGrid.HexCenter(thrown.LandingHex) - _layout.Origin, .06f);
        Vector3 impactPos = Point(FalloutGrid.HexCenter(impactHex) - _layout.Origin, impactHeight);
        if (thrown.Impact == ThrownImpactKind.ThickStoneWall)
            impactPos -= dir * 0.25f;
        Vector3 midArcPos = (start + impactPos) * 0.5f + Vector3.Up * Math.Clamp(start.DistanceTo(impactPos) * 0.14f + 0.45f, 0.45f, 1.35f);
        var visualState = new ThrownGroundVisualState(thrown.OriginHex, thrown.TargetHex, thrown.LandingHex, thrown.Impact, thrown.ObstacleKey, thrown.ObstacleHex);
        Vector3 endPos = SpearEndWorldPosition(groundPos, visualState);
        string restingPose = ResolveRestingPose(thrown.Impact);

        Node3D? groundNode = _groundNodes.LastOrDefault(n => IsInstanceValid(n) && n.GetMeta("hex").AsInt32() == thrown.LandingHex);
        Node3D? groundSpear = groundNode?.GetNodeOrNull<Node3D>("Spear3DModel");
        bool has3D = isSpear && (groundSpear != null || ActorScene(SpearModel) != null);

        const int arcSamples = 8;
        _lastThrownFlight = new ThrownFlightTelemetry(has3D, start, midArcPos, impactPos, endPos, thrown.Impact, restingPose, arcSamples);
        if (!has3D || !AnimateCombat) return;

        Node3D? flying = CreateWorldSpearModelInstance();
        if (flying == null) return;
        flying.Name = "FlyingSpearProjectile3D";
        if (_flyingSpearLayer == null || !IsInstanceValid(_flyingSpearLayer))
        {
            _flyingSpearLayer = new Node3D { Name = "FlyingProjectiles" };
            _world.AddChild(_flyingSpearLayer);
        }
        _flyingSpearLayer.AddChild(flying);
        flying.Visible = false;
        if (groundSpear != null) groundSpear.Visible = false;

        double flightDuration = Math.Clamp(start.DistanceTo(impactPos) / 14.0, 0.18, 0.48) / EffectiveAnimationSpeed;
        double bounceDuration = thrown.Impact is ThrownImpactKind.ThickStoneWall or ThrownImpactKind.CritterHit or ThrownImpactKind.SceneryObstacle
            ? 0.16 / EffectiveAnimationSpeed : 0.08 / EffectiveAnimationSpeed;

        void UpdateArc(float t)
        {
            if (!GodotObject.IsInstanceValid(flying)) return;
            float u = 1f - t;
            Vector3 pos = u * u * start + 2f * u * t * midArcPos + t * t * impactPos;
            Vector3 tangent = (2f * u * (midArcPos - start) + 2f * t * (impactPos - midArcPos)).Normalized();
            flying.GlobalPosition = pos;
            if (tangent.LengthSquared() > 1e-4f)
                flying.LookAt(pos + tangent, Vector3.Up);
        }

        Tween tween = flying.CreateTween();
        if (releaseDelay > 0.001) tween.TweenInterval(releaseDelay);
        tween.TweenCallback(Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(flying)) return;
            flying.Visible = true;
            UpdateArc(0f);
        }));
        tween.TweenMethod(Callable.From<float>(UpdateArc), 0f, 1f, flightDuration);
        if (thrown.Impact == ThrownImpactKind.ThickStoneWall)
        {
            Vector3 bouncePeak = (impactPos + endPos) * 0.5f + Vector3.Up * 0.35f;
            tween.TweenMethod(Callable.From<float>(t =>
            {
                if (!GodotObject.IsInstanceValid(flying)) return;
                float u = 1f - t;
                flying.GlobalPosition = u * u * impactPos + 2f * u * t * bouncePeak + t * t * endPos;
                flying.RotateY((float)(bounceDuration * 8.0 * t));
            }), 0f, 1f, bounceDuration);
        }
        else if (thrown.Impact != ThrownImpactKind.ThinMetalWall)
        {
            tween.TweenProperty(flying, "global_position", endPos, bounceDuration);
        }
        else
        {
            tween.TweenInterval(bounceDuration);
        }
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(groundSpear)) groundSpear!.Visible = true;
            if (GodotObject.IsInstanceValid(flying)) flying.QueueFree();
        }));
        Busy(releaseDelay + flightDuration + bounceDuration);
    }

    private Node3D? CreateWorldHerbModelInstance(bool isBroc, int hex)
    {
        string path = ArroyoOverhaulDir + (isBroc ? "ArroyoBrocFlower.glb" : "ArroyoXanderRoot.glb");
        ArroyoAsset? asset = LoadArroyoAsset(path);
        if (asset == null) return null;

        Node3D inst = asset.Scene.Instantiate<Node3D>();
        inst.Name = isBroc ? "WorldBrocFlowerModel" : "WorldXanderRootModel";
        float assetH = Math.Max(0.01f, asset.Bounds.Size.Y);
        // Broc Flower: tall upright leafy stalk with vibrant orange blooms (~1.22m tall);
        // Xander Root: weathered turnip-like root bulb partially emerging from desert soil with ferny crown (~1.14m tall)
        float targetH = isBroc ? 1.22f : 1.14f;
        float scale = targetH / assetH;
        float yaw = HashFloat(hex, isBroc ? 41 : 83) * Mathf.Tau;
        // GroundItem node sits at y = +0.06m; Broc Flower base meets dirt at y = -0.07m, Xander Root embeds lower tendrils at y = -0.15m.
        float localFloorY = isBroc ? -0.07f : -0.15f;
        Vector3 anchor = asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);
        var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
        inst.Transform = new Transform3D(basis, new Vector3(0f, localFloorY, 0f) - basis * anchor);
        // Enforce crisp alpha-scissor foliage & double-sided leaves in Godot 4 so herb leaves never render as opaque cards.
        foreach (Node ch in inst.FindChildren("*", nameof(MeshInstance3D), true, false))
        {
            if (ch is not MeshInstance3D mi || mi.Mesh == null) continue;
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                if (mi.GetActiveMaterial(s) is BaseMaterial3D baseMat)
                {
                    var matCopy = (BaseMaterial3D)baseMat.Duplicate();
                    matCopy.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                    matCopy.AlphaScissorThreshold = 0.42f;
                    matCopy.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                    matCopy.Roughness = MathF.Max(matCopy.Roughness, 0.80f);
                    mi.SetSurfaceOverrideMaterial(s, matCopy);
                }
            }
        }
        return inst;
    }

    // Thrown & wild ground items lying on this map and elevation: 3D spear, 3D Broc Flower / Xander Root, or fallback bar.
    private void RefreshGroundItems()
    {
        if (_groundLayer != null) { _world.RemoveChild(_groundLayer); _groundLayer.QueueFree(); }
        _groundLayer = new Node3D { Name = "GroundItems" }; _world.AddChild(_groundLayer);
        _groundNodes.Clear();
        if (_campaign == null || _layout == null) return;
        _groundMesh ??= _resources.Own(new BoxMesh { Size = new Vector3(1.1f, .07f, .09f) });
        _groundMaterial ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color("c9a46b"), Roughness = .8f });
        var activeKeys = _campaign.GroundItems.Select(g => (g.Item.Place.Map, g.Item.ItemKey, g.Item.Place.Hex)).ToHashSet();
        foreach (var stale in _thrownGroundVisuals.Keys.Where(k => !activeKeys.Contains(k)).ToArray())
            _thrownGroundVisuals.Remove(stale);

        foreach (var (sourceMap, item) in _campaign.GroundItems.Where(g => g.Item.Place.Map == _campaign.CurrentMap && g.Item.Place.Elevation == _elevation))
        {
            var node = new Node3D { Name = $"Ground_{item.ItemKey.Replace(':', '_')}_{item.Place.Hex}", Position = Point(FalloutGrid.HexCenter(item.Place.Hex) - _layout.Origin, .06f) };
            node.SetMeta("source_map", sourceMap); node.SetMeta("item_key", item.ItemKey); node.SetMeta("hex", item.Place.Hex);
            int? groundPid = _campaign.GroundSource(sourceMap, item)?.Header.Pid;
            bool isSpear = groundPid == SpearPid;
            // Original Fallout 2 pro_item.msg PIDs: 271 = Broc Flower, 272 = Xander Root
            // (ArgardenHerbProfile's constant names are inverted relative to pro_item.msg, so match exact PIDs here!)
            bool isBroc = groundPid == 271;
            bool isXander = groundPid == 272;
            Node3D? spear3d = isSpear ? CreateWorldSpearModelInstance() : null;
            Node3D? herb3d = (isBroc || isXander) ? CreateWorldHerbModelInstance(isBroc, item.Place.Hex) : null;
            var fallback = new MeshInstance3D { Name = "FallbackBar", Mesh = _groundMesh, MaterialOverride = _groundMaterial, RotationDegrees = new Vector3(0, 35, 0), Visible = spear3d == null && herb3d == null };
            node.AddChild(fallback);
            if (herb3d != null)
            {
                node.AddChild(herb3d);
                node.SetMeta("uses_3d_herb", isBroc ? "broc" : "xander");
            }
            if (spear3d != null)
            {
                _thrownGroundVisuals.TryGetValue((item.Place.Map, item.ItemKey, item.Place.Hex), out ThrownGroundVisualState? state);
                ThrownImpactKind impact = state?.Impact ?? ThrownImpactKind.Ground;
                string restingPose = ResolveRestingPose(impact);
                Vector3 dir = state != null ? ThrowDirectionXZ(state.OriginHex, state.ObstacleHex ?? state.TargetHex) : new Vector3(0.8f, 0f, 0.6f).Normalized();
                float baseYaw = Mathf.Atan2(-dir.X, -dir.Z);
                if (impact == ThrownImpactKind.ThinMetalWall)
                {
                    spear3d.Position = new Vector3(dir.X * 0.14f, 0.68f, dir.Z * 0.14f);
                    spear3d.Rotation = new Vector3(Mathf.DegToRad(-22f), baseYaw, 0f);
                }
                else if (impact == ThrownImpactKind.ThickStoneWall)
                {
                    spear3d.Position = new Vector3(-dir.X * 0.68f, 0f, -dir.Z * 0.68f);
                    spear3d.Rotation = new Vector3(0f, baseYaw + Mathf.DegToRad(145f), 0f);
                }
                else
                {
                    spear3d.Position = Vector3.Zero;
                    spear3d.Rotation = new Vector3(0f, baseYaw + Mathf.DegToRad(18f), 0f);
                }
                node.AddChild(spear3d);
                node.SetMeta("uses_3d_spear", true);
                node.SetMeta("impact_kind", impact.ToString());
                node.SetMeta("resting_pose", restingPose);
            }
            var caption = new Label3D { Name = "GroundLabel", Text = $"{GroundName(sourceMap, item)}{(item.Quantity > 1 ? $" ×{item.Quantity}" : "")}\nclique para recolher",
                Position = new Vector3(0, 1.2f, 0), FontSize = 30, PixelSize = .012f, Modulate = new Color("f2d9a8"),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true };
            node.AddChild(caption); RegisterWorldLabel(caption);
            _groundLayer.AddChild(node); _groundNodes.Add(node);
        }
    }

    private string GroundName(int sourceMap, GroundItem item) =>
        _campaign!.GroundSource(sourceMap, item) is { } source && OriginalText(source)?.Name is { } name ? ShortName(name) : item.ItemKey;

    /// <summary>J beside a thrown item picks it up (CE actionPickUp), in a fight too on the player's turn; false when none lies within reach.</summary>
    private bool PickUpGroundItem()
    {
        if (_campaign == null) return false;
        var near = _campaign.GroundItems.Where(g => g.Item.Place.Map == _campaign.CurrentMap && g.Item.Place.Elevation == _campaign.Location.Elevation
            && FalloutGrid.Distance(_campaign.Location.Hex, g.Item.Place.Hex) <= 1).ToArray();
        if (near.Length == 0) return false;
        var (sourceMap, item) = near[0];
        PickUpGround(sourceMap, item);
        return true;
    }

    // One ground row into the bag (CE actionPickUp): the session re-checks custody, reach, turn and carry weight.
    private ItemTakeStatus PickUpGround(int sourceMap, GroundItem item)
    {
        string name = GroundName(sourceMap, item);
        ItemTakeStatus status = _campaign!.PickUp(sourceMap, item, _walker?.Moving == true);
        string message = status == ItemTakeStatus.Ready ? $"{name} recolhido para a bolsa · B para empunhar"
            : status == ItemTakeStatus.Busy ? "Aguarde: termine de andar ou espere o seu turno."
            : status == ItemTakeStatus.TooFar ? $"{name} está longe demais para recolher."
            : status == ItemTakeStatus.OverCapacity ? $"{name} pesa demais para a carga atual." : $"{name}: não dá para recolher agora.";
        _hud.Navigation(_walker != null, _walkMode, message);
        _hud.Modular.AppendLog("exploration", status == ItemTakeStatus.Ready ? $"Você recolhe {name}." : PlayerNavigationMessage(message), repeat: true);
        RefreshGroundItems(); RefreshBag(); RefreshDoorAction(); RefreshModularHud();
        return status;
    }

    // ---- Mouse pickup during a fight (the thrown spear) ----
    private FriendlyGroundTarget? _combatGroundPending;
    private bool _combatGroundHover;

    // Cheapest legal hex from which the player can take the row: where it stands, a neighbour or the row's own hex.
    private int? CombatGroundApproach(CombatantState player, GroundItem item, out CombatActionPreview? move, out CombatActionStatus refusal)
    {
        move = null; refusal = CombatActionStatus.Unreachable;
        if (FalloutGrid.Distance(player.Hex, item.Place.Hex) <= 1) return player.Hex;
        int? best = null;
        foreach (int? candidate in Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(item.Place.Hex, d)).Append(item.Place.Hex))
        {
            if (candidate is not int hex) continue;
            CombatActionPreview preview = _combat!.Preview(CombatActionProposal.Move(player.Id, hex));
            if (preview.Status == CombatActionStatus.Ready)
            {
                if (move == null || preview.ActionPointCost < move.ActionPointCost) { move = preview; best = hex; }
            }
            else if (preview.Status == CombatActionStatus.NotEnoughActionPoints) refusal = preview.Status;
        }
        return best;
    }

    private string CombatGroundHint(CombatantState player, FriendlyGroundTarget target)
    {
        string name = GroundName(target.SourceMap, target.Item);
        int? at = CombatGroundApproach(player, target.Item, out CombatActionPreview? move, out CombatActionStatus refusal);
        if (at == null) return $"Recolher {name}: {Refusal(refusal)}";
        return at == player.Hex ? $"Recolher {name}: ao lado · clique para pegar (0 AP)"
            : $"Recolher {name}: andar {move!.ActionPointCost} AP e pegar · restam {move.ActionPointsAfter}";
    }

    // Click on a ground item in a fight: take it from beside it, else walk (spending movement AP) and take it on arrival.
    private void CombatPickUpGround(FriendlyGroundTarget target)
    {
        if (CombatAnimationBlocksInput || _campaign == null) return;
        if (_combat?.Active is not { IsPlayer: true } player) { NavigationStatus("Aguarde: é o turno da criatura."); return; }
        ObserveFriendlyGround(target);
        int? at = CombatGroundApproach(player, target.Item, out CombatActionPreview? move, out CombatActionStatus refusal);
        if (at == null) { NavigationStatus($"Não dá para recolher {GroundName(target.SourceMap, target.Item)}: {Refusal(refusal)}."); return; }
        if (at == player.Hex) { PickUpGround(target.SourceMap, target.Item); _combatHoverKey = ""; return; }
        if (PathWaitsForOpeningDoor(move!.Path)) return;
        CombatActionResult result = _combat.Execute(CombatActionProposal.Move(player.Id, at.Value));
        ApplyCombatResult(result);
        if (result.Status == CombatActionStatus.Ready) _combatGroundPending = target;
    }

    // The walk toward a ground item ended: take it once the step animation has finished and it is still the player's turn.
    private void CompleteCombatGroundPickup()
    {
        if (_combatGroundPending is not { } target || CombatAnimationBlocksInput) return;
        _combatGroundPending = null;
        if (_campaign == null || _combat?.Active is not { IsPlayer: true }) return;
        var current = _campaign.GroundItems.FirstOrDefault(g => g.SourceMap == target.SourceMap && g.Item == target.Item).Item;
        if (current != null) PickUpGround(target.SourceMap, current);
        _combatHoverKey = "";
    }

    // Z switches the striking hand between its weapon's attacks (the spear's thrust and throw), in a fight on the player's turn.
    private void ToggleAttackMode()
    {
        if (_campaign == null) return;
        int logged = _combat?.Log.Count ?? 0;
        HandStatus status = _campaign.ToggleAttackMode(_walker?.Moving == true);
        if (status == HandStatus.Ready && _combat != null) { _combatWeapon = NamedWeapon(_combat.Get("player").Weapon); ApplyCombatEvents(_combat.Log.Skip(logged).ToArray()); }
        Hand hand = _combat?.Get("player") is { } player ? player.RightHandActive ? Hand.Right : Hand.Left : _campaign.ActiveHand;
        CombatWeapon weapon = _campaign.HandWeapon(hand);
        NavigationStatus(status switch
        {
            HandStatus.Ready => $"{HandBlowName(hand)}: {(weapon.Throws ? $"arremesso · {weapon.ActionPoints} AP, até {weapon.Range} hexes (3 × FOR no máximo)" : $"golpe · {weapon.ActionPoints} AP")} · {HandsLine()}",
            HandStatus.NoItem => "A mão ativa está vazia: só soco ou chute.",
            HandStatus.Unsupported => "Esta arma tem um só modo de ataque.",
            HandStatus.InCombat => "Aguarde: é o turno da criatura.",
            _ => "Pare de andar para trocar o modo de ataque."
        });
        RefreshModularHud();
        RefreshDoorAction();
    }

    // Right-click on the bottom attack box cycles all modes of the active hand, including aimed (VATS) shots.
    private void CycleWeaponAttackMode()
    {
        if (_campaign == null) return;
        int logged = _combat?.Log.Count ?? 0;
        HandStatus status = _campaign.CycleAttackMode(_walker?.Moving == true);
        if (status == HandStatus.Ready && _combat != null) { _combatWeapon = NamedWeapon(_combat.Get("player").Weapon); ApplyCombatEvents(_combat.Log.Skip(logged).ToArray()); }
        Hand hand = _combat?.Get("player") is { } player ? player.RightHandActive ? Hand.Right : Hand.Left : _campaign.ActiveHand;
        CombatWeapon weapon = _campaign.HandWeapon(hand);
        bool aimed = _campaign.UsesAimedMode(hand);
        int ap = weapon.ActionPoints + (aimed ? 1 : 0);
        NavigationStatus(status switch
        {
            HandStatus.Ready => aimed
                ? $"{HandBlowName(hand)}: mirado (VATS) · {ap} AP · {HandsLine()}"
                : $"{HandBlowName(hand)}: {(weapon.Throws ? $"arremesso · {ap} AP, até {weapon.Range} hexes (3 × FOR no máximo)" : weapon.Burst ? $"rajada · {ap} AP" : $"golpe · {ap} AP")} · {HandsLine()}",
            HandStatus.Unsupported when _campaign.HoldsUsableItem(hand) => "Este item tem apenas o modo USAR.",
            HandStatus.Unsupported => "Esta arma tem um só modo de ataque disponível.",
            HandStatus.InCombat => "Aguarde: é o turno da criatura.",
            _ => "Pare de andar para trocar o modo de ataque."
        });
        _combatHoverKey = "";
        RefreshModularHud();
        RefreshCombatView();
        RefreshDoorAction();
    }
}
