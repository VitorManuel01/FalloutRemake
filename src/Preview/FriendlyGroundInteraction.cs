using System;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private FriendlyGroundTarget? _friendlyGround;
    private PendingFriendlyGround? _friendlyGroundPending;
    private sealed record FriendlyGroundTarget(int SourceMap, GroundItem Item, Node3D Node)
    {
        public string Identity => $"ground:{SourceMap}:{Item.OwnerKey}:{Item.ItemKey}:{Item.Place.Hex}";
    }
    private sealed record PendingFriendlyGround(Guid Session, int Map, int Elevation, int TargetHex, FriendlyGroundTarget Target, bool AfterStop = false);

    private FriendlyGroundTarget? FriendlyGroundAtScreen(Vector2 screen)
    {
        if (_campaign == null || _layout == null) return null;
        foreach (var node in _groundNodes.Where(n => IsInstanceValid(n) && n.IsVisibleInTree())
            .OrderBy(n => _camera.GlobalPosition.DistanceSquaredTo(n.GlobalPosition)))
        {
            int map = node.GetMeta("source_map").AsInt32(), hex = node.GetMeta("hex").AsInt32();
            string key = node.GetMeta("item_key").AsString();
            var item = _campaign.GroundItems.FirstOrDefault(g => g.SourceMap == map && g.Item.ItemKey == key
                && g.Item.Place.Map == _campaign.CurrentMap && g.Item.Place.Elevation == _elevation && g.Item.Place.Hex == hex).Item;
            if (item == null) continue;
            // Ground items have their own runtime layer, not a forged original MAP root/collider.
            Vector2 center = _camera.UnprojectPosition(node.GlobalPosition);
            Rect2 box = new(center, Vector2.Zero);
            foreach (float x in new[] { -.65f, .65f }) foreach (float z in new[] { -.18f, .18f })
                box = box.Expand(_camera.UnprojectPosition(node.GlobalPosition + new Vector3(x, .1f, z)));
            if (!box.Grow(5).HasPoint(screen)) continue;
            using var ray = PhysicsRayQueryParameters3D.Create(_camera.ProjectRayOrigin(center), node.GlobalPosition + Vector3.Up * .05f, 1);
            using var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
            if (hit.TryGetValue("position", out Variant obstruction) && obstruction.AsVector3().DistanceTo(node.GlobalPosition) > .25f) continue;
            return new(map, item, node);
        }
        return null;
    }

    private void ObserveFriendlyGround(FriendlyGroundTarget target)
    {
        ulong now = Time.GetTicksMsec();
        if (_friendlyLookTimes.TryGetValue(target.Identity, out ulong before) && now - before < 4000) return;
        _friendlyLookTimes[target.Identity] = now;
        _hud.Modular.AppendLog("look", $"Você vê {GroundName(target.SourceMap, target.Item)}.");
    }

    private void BeginFriendlyGroundInteraction(FriendlyGroundTarget target)
    {
        if (_campaign == null || _walker == null || _navigation == null || InCombat || InspectorOpen) return;
        if (_walker.Moving)
        {
            StopWalking();
            if (_walker.Moving)
            { _friendlyGroundPending = new(_campaign.SessionToken, _campaign.CurrentMap, _elevation, -1, target, AfterStop: true); return; }
        }
        if (FalloutGrid.Distance(_walker.CurrentHex, target.Item.Place.Hex) <= 1) { ExecuteFriendlyGroundInteraction(target); return; }
        var reach = _navigation.ReachableFrom(_walker.CurrentHex);
        int? at = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(target.Item.Place.Hex, d)).Append(target.Item.Place.Hex)
            .Where(t => t.HasValue && reach.Distance(t.Value) >= 0 && !_navigation.IsExit(t.Value) && !_navigation.IsHazard(t.Value))
            .OrderBy(t => reach.Distance(t!.Value)).ThenBy(t => t).FirstOrDefault();
        if (at == null) { NavigationStatus("Não há caminho até esse item."); return; }
        var route = RequestWalk(at.Value);
        if (route.Status == RouteStatus.Ready)
            _friendlyGroundPending = new(_campaign.SessionToken, _campaign.CurrentMap, _elevation, at.Value, target);
    }

    private void CompleteFriendlyGroundApproach()
    {
        if (_friendlyGroundPending is not { } pending || _campaign == null || _walker == null) return;
        if (pending.Session != _campaign.SessionToken || pending.Map != _campaign.CurrentMap || pending.Elevation != _elevation
            || InCombat || InspectorOpen || _walkMode || _walker.StopRequested && !pending.AfterStop)
        { CancelFriendlyInteraction(); return; }
        if (_walker.Moving) return;
        CancelFriendlyInteraction();
        if (pending.AfterStop) { BeginFriendlyGroundInteraction(pending.Target); return; }
        if (_walker.CurrentHex == pending.TargetHex) ExecuteFriendlyGroundInteraction(pending.Target);
    }

    private void ExecuteFriendlyGroundInteraction(FriendlyGroundTarget target)
    {
        if (_campaign == null || _walker?.Moving != false || InCombat || InspectorOpen) return;
        // The original runtime validates quantity, custody, map, reach and carry weight again at commit.
        var current = _campaign.GroundItems.FirstOrDefault(g => g.SourceMap == target.SourceMap && g.Item == target.Item).Item;
        if (current == null) return;
        ItemTakeStatus status = _campaign.PickUp(target.SourceMap, current, false);
        string name = GroundName(target.SourceMap, current);
        NavigationStatus(status == ItemTakeStatus.Ready ? $"{name} recolhido para a bolsa."
            : status == ItemTakeStatus.OverCapacity ? $"{name} pesa demais para a carga atual." : "Não foi possível recolher esse item agora.");
        RefreshGroundItems(); RefreshBag(); RefreshDoorAction(); RefreshModularHud();
        _friendlyGround = null; _friendlyHoverTime = 0; _friendlyObservedThisHover = false;
    }
}
