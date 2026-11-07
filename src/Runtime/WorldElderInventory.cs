using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>v14: delivery receipt, distinct from the dialogue's projected L7 flag. False preserves legacy grants as pending.</summary>
public sealed record SavedElderInventory([property: JsonRequired] bool Delivered);

public sealed partial class WorldSession
{
    private SavedElderInventory? _elderInventory;
    public bool ElderItemsDelivered => _elderInventory?.Delivered == true;
    public bool ElderItemsPending => ElderQuestGranted && !ElderItemsDelivered;
    public Prototype? InventoryPrototype(int sourceMap, MapObject item) =>
        _areas.TryGetValue(sourceMap, out var area) ? area.Items.PrototypeOf(item) : null;

    private sealed record ElderItems(WorldArea Area, string Owner, MapObject Caps, MapObject Flask, Prototype CapsPrototype, Prototype FlaskPrototype);
    private static string ElderFlaskKey(ArroyoElderQuestProfile profile) => "grant:elder:" + profile.Fingerprint + ":vic-flask";

    private ElderItems PrepareElderItems(ArroyoElderQuestProfile profile)
    {
        if (!_areas.TryGetValue(4, out var area) || ArroyoElderSource.Match(area.Map) is not { } elder
            || elder.Key != profile.ActorKey || _defeated.ContainsKey((4, elder.Key)))
            throw new InvalidDataException("Elder reward requires its verified living source actor.");
        var caps = elder.Inventory.SingleOrDefault(e => e.Object.Key == profile.CapsItemKey);
        var capsPrototype = ItemPrototype(4, ArroyoElderQuestProfile.CapsPid);
        var flaskPrototype = ItemPrototype(4, ArroyoElderQuestProfile.FlaskPid);
        if (caps is not { Quantity: ArroyoElderQuestProfile.ElderCapsAmount, Object.Header.Pid: ArroyoElderQuestProfile.CapsPid }
            || capsPrototype is not { Type: 0, Subtype: 5, BaseWeight: 0, Resource.Sha256: ArroyoElderQuestProfile.CapsPrototypeHash }
            || flaskPrototype is not { Type: 0, Subtype: 5, BaseWeight: 2, Resource.Sha256: ArroyoElderQuestProfile.FlaskPrototypeHash })
            throw new InvalidDataException("Elder reward inventory or prototypes are unavailable or changed.");
        // Created by Node015, not read from the MAP: no original object ID or binary offset is invented.
        var flask = new MapObject(ElderFlaskKey(profile), -1, 0, 0, elder.ContainerElevation,
            new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, flaskPrototype.Fid, 0, elder.Header.Elevation,
                ArroyoElderQuestProfile.FlaskPid, 0, 0, 0, 0, -1, -1),
            0, 0, 0, flaskPrototype.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
        return new(area, elder.Key, caps.Object, flask, capsPrototype, flaskPrototype);
    }

    private ItemTakeStatus ElderItemWeight(ElderItems items)
    {
        long? carried = CarriedWeight;
        long? unit = CarryWeight.UnitWeight(items.FlaskPrototype, items.Flask);
        if (!carried.HasValue || !unit.HasValue) return ItemTakeStatus.WeightUnavailable;
        return carried.Value > CarryCapacity || unit.Value > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }

    private void DeliverElderItems(ArroyoElderQuestProfile profile)
    {
        if (_elderInventory != null) throw new InvalidDataException("Elder inventory grant already has a receipt.");
        ElderItems items = PrepareElderItems(profile);
        ItemTakeStatus status = ElderItemWeight(items);
        if (status != ItemTakeStatus.Ready) throw new InvalidDataException(status == ItemTakeStatus.OverCapacity
            ? "Libere espaço de carga para receber o cantil da anciã."
            : "Não foi possível verificar o peso dos itens carregados.");
        items.Area.Items.GrantElderItems(items.Owner, items.Caps, items.Flask, items.CapsPrototype, items.FlaskPrototype);
        _elderInventory = new(true);
    }

    /// <summary>Explicit collection for old v10-v13 saves that recorded the quest but never delivered its items.</summary>
    public ItemTakeStatus ClaimElderItems(bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (!ElderItemsPending) return ItemTakeStatus.Unavailable;
        if (sessionToken.HasValue && sessionToken != SessionToken || templeToken.HasValue && templeToken != TempleToken)
            throw new InvalidDataException("Elder inventory claim token is stale.");
        if (moving) return ItemTakeStatus.Busy;
        var profile = ResolveElderQuestProfile();
        var items = PrepareElderItems(profile);
        ItemTakeStatus status = ElderItemWeight(items);
        if (status != ItemTakeStatus.Ready) return status;
        items.Area.Items.GrantElderItems(items.Owner, items.Caps, items.Flask, items.CapsPrototype, items.FlaskPrototype);
        _elderInventory = new(true); TempleRevision++;
        return ItemTakeStatus.Ready;
    }

    private void RestoreElderInventory(WorldCheckpoint checkpoint)
    {
        if (!ElderQuestGranted)
        {
            if (checkpoint.ElderInventory != null) throw new InvalidDataException("Elder inventory receipt requires the committed quest.");
            return;
        }
        _elderInventory = checkpoint.Version < 14 ? new(false) : checkpoint.ElderInventory
            ?? throw new InvalidDataException("Elder quest requires an explicit inventory receipt.");
        if (!_elderInventory.Delivered) return;
        var map = _areas[4].Map;
        var profile = _elderQuestProfile?.Invoke(map) ?? new ArroyoElderQuestProfile(map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash);
        var items = PrepareElderItems(profile);
        items.Area.Items.GrantElderItems(items.Owner, items.Caps, items.Flask, items.CapsPrototype, items.FlaskPrototype);
    }

    private void ValidateElderInventory()
    {
        if (ElderQuestGranted != (_elderInventory != null)) throw new InvalidDataException("Elder inventory receipt disagrees with quest state.");
        if (!ElderItemsDelivered) return;
        var map = _areas[4].Map;
        var profile = _elderQuestProfile?.Invoke(map) ?? new ArroyoElderQuestProfile(map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash);
        if (!_areas[4].Items.HasElderGrant(profile.ActorKey, profile.CapsItemKey, ElderFlaskKey(profile)))
            throw new InvalidDataException("Elder inventory grant no longer matches its delivery receipt.");
    }
}
