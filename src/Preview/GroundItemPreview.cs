using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private Node3D? _groundLayer;
    private readonly List<Node3D> _groundNodes = new();
    private BoxMesh? _groundMesh;
    private StandardMaterial3D? _groundMaterial;

    // Thrown items lying on this map and elevation: a long bar with its name, in their own layer (never MAP roots).
    private void RefreshGroundItems()
    {
        if (_groundLayer != null) { _world.RemoveChild(_groundLayer); _groundLayer.QueueFree(); }
        _groundLayer = new Node3D { Name = "GroundItems" }; _world.AddChild(_groundLayer);
        _groundNodes.Clear();
        if (_campaign == null || _layout == null) return;
        _groundMesh ??= _resources.Own(new BoxMesh { Size = new Vector3(1.1f, .07f, .09f) });
        _groundMaterial ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color("c9a46b"), Roughness = .8f });
        foreach (var (sourceMap, item) in _campaign.GroundItems.Where(g => g.Item.Place.Map == _campaign.CurrentMap && g.Item.Place.Elevation == _elevation))
        {
            var node = new Node3D { Name = $"Ground_{item.ItemKey.Replace(':', '_')}_{item.Place.Hex}", Position = Point(FalloutGrid.HexCenter(item.Place.Hex) - _layout.Origin, .06f) };
            node.SetMeta("source_map", sourceMap); node.SetMeta("item_key", item.ItemKey); node.SetMeta("hex", item.Place.Hex);
            node.AddChild(new MeshInstance3D { Mesh = _groundMesh, MaterialOverride = _groundMaterial, RotationDegrees = new Vector3(0, 35, 0) });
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
