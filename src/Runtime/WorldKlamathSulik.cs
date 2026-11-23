using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

internal static class KlamathSulik
{
    public const string Program = "scripts/kcsulik.int";
    public const int ProgramSize = 58142;
    public const string ProgramHash = "9308DC31AA6F3B2B471B51BEEDCE8B7EBF221EE6EA07C10929235DA103E1B550";
    public const int Pid = 0x01000061, Sid = 0x04000023;
    public const int DebtGlobal = 235, WaitingLocal = 11, PartyLocal = 12;
    public const int TownTeam = 43;

    public static bool Verified(IntProgram program) => program.Source.Path == Program
        && program.Source.Size == ProgramSize && program.Source.Sha256 == ProgramHash;
}

public sealed partial class WorldSession
{
    private bool IsKlamathSulik(int map, MapObject npc) => map == PrologueWorldMap.Downtown
        && npc.Header.Pid == KlamathSulik.Pid && npc.Header.Sid == KlamathSulik.Sid
        && ScriptProfile()?.Program(KlamathSulik.Program) is { } program && KlamathSulik.Verified(program)
        && _areas[map].Map.ScriptBindings.Any(b => b.Sid == npc.Header.Sid && b.Program.Sha256 == KlamathSulik.ProgramHash);

    private bool RecruitedSulik(int map, MapObject npc) => IsKlamathSulik(map, npc)
        && GlobalValue(KlamathSulik.DebtGlobal) == 1 && LocalBlock(map, npc.Header.Sid)?.ElementAtOrDefault(KlamathSulik.PartyLocal) > 0;

    private bool SulikDialogueActor(int map, MapObject npc) =>
        (map == PrologueWorldMap.Downtown && !SulikAwayFromHome(map, npc.Key)
            || map == PrologueWorldMap.Mall && SulikAt(map)?.Key == npc.Key)
        && IsKlamathSulik(PrologueWorldMap.Downtown, npc);

    // The original wait timestamp is the authority. Keep the registered identity, placement and custody while off the roster.
    private bool SulikWaiting(int map, string key) => SulikAt(map)?.Key == key
        && LocalBlock(PrologueWorldMap.Downtown, KlamathSulik.Sid)?.ElementAtOrDefault(KlamathSulik.WaitingLocal) > 0;

    private void EnterWaitingSulikMap()
    {
        // map_enter_p_proc assigns the town team only when he is physically here and absent from the party.
        if (SulikAt(CurrentMap) is { Key: var key, Equipment: var companion } && SulikWaiting(CurrentMap, key))
            companion.SulikTeam = KlamathSulik.TownTeam;
    }

    private (int Strength, (InventoryEntry Entry, Prototype Prototype)[] Stock)? PlanSulikRecruitment(MapObject npc)
    {
        if (!IsKlamathSulik(CurrentMap, npc) || _activeFight != null || IsDefeated(CurrentMap, npc.Key)
            || npc.Header.Elevation != Location.Elevation || HumanCompanionStrength(CurrentMap, npc) is not int strength) return null;
        // The same paid quest can lead here again. CE party_add is idempotent for the same object.
        if (_companionEquipment.ContainsKey((CurrentMap, npc.Key))) return (strength, Array.Empty<(InventoryEntry, Prototype)>());
        var stock = new List<(InventoryEntry, Prototype)>();
        var items = Current.Items;
        if (!items.CanGrantScriptItem(npc.Key, created: false) || items.Stored.Length + npc.Inventory.Length > ItemTransferSession.MaxUses) return null;
        var remaining = items.Contents(npc.Key).ToDictionary(i => i.Key, i => i.Quantity, StringComparer.Ordinal);
        foreach (InventoryEntry source in npc.Inventory)
        {
            int quantity = remaining.GetValueOrDefault(source.Object.Key);
            if (quantity <= 0) continue;
            InventoryEntry entry = source with { Quantity = quantity };
            if (items.PrototypeOf(entry.Object) is not { Type: 0 } prototype || Box(CurrentMap, entry.Object) > 0
                || !items.CanGrantBarterItem(npc.Key, entry.Object, entry.Quantity)) return null;
            stock.Add((entry, prototype));
        }
        long? weight = CarryWeight.Total(stock.Select(s => (UnitWeight(CurrentMap, s.Item1.Object), s.Item1.Quantity)));
        return weight.HasValue && weight.Value <= CarryWeight.CapacityForStrength(strength) ? (strength, stock.ToArray()) : null;
    }

    private void RecruitSulik(MapObject npc, int strength, (InventoryEntry Entry, Prototype Prototype)[] stock)
    {
        if (!_companionEquipment.TryAdd((CurrentMap, npc.Key), new(strength, travelsInKlamath: true))) return;
        foreach (var (entry, prototype) in stock)
        {
            Current.Items.GrantScriptItem(npc.Key, entry.Object, prototype, entry.Quantity);
            Current.Items.Store(npc.Key, entry.Object.Key, entry.Quantity, CurrentMap, CompanionDestination(npc.Key));
        }
    }

    // The ledger and the original script remain anchored to Downtown. Only this placement follows the player.
    private static bool SulikTravelMap(int map) => map is PrologueWorldMap.Downtown or PrologueWorldMap.Mall;

    private bool SulikAwayFromHome(int map, string key) => map == PrologueWorldMap.Downtown
        && _companionEquipment.TryGetValue((map, key), out var equipment) && equipment.Position is { Map: not PrologueWorldMap.Downtown };

    private MapObject ProjectSulik(int map, MapObject source)
    {
        if (!_companionEquipment.TryGetValue((PrologueWorldMap.Downtown, source.Key), out var companion)
            || !companion.TravelsInKlamath) return source;
        var at = companion.Position;
        if ((at?.Map ?? PrologueWorldMap.Downtown) != map)
            return source with { Header = source.Header with { Tile = -1, Flags = source.Header.Flags | HexNavigation.Hidden } };
        return source with
        {
            Header = source.Header with { Tile = at?.Hex ?? source.Header.Tile, Elevation = at?.Elevation ?? source.Header.Elevation,
                Rotation = at?.Rotation ?? source.Header.Rotation, Flags = source.Header.Flags | HexNavigation.NoBlock },
            ContainerElevation = at?.Elevation ?? source.ContainerElevation
        };
    }

    private (string Key, CompanionEquipment Equipment)? SulikAt(int map)
    {
        foreach (var (id, equipment) in _companionEquipment)
            if (equipment.TravelsInKlamath && (equipment.Position?.Map ?? id.Map) == map) return (id.Key, equipment);
        return null;
    }

    /// <summary>One projected actor from Downtown when it is present in another map. Its source key is unchanged.</summary>
    public MapObject[] ExtraPartyActors(int map)
    {
        if (map == PrologueWorldMap.Downtown || SulikAt(map) is not { Key: var key }
            || CompanionSource(PrologueWorldMap.Downtown, key) is not { } source) return Array.Empty<MapObject>();
        return new[] { ProjectSulik(map, source) };
    }

    private MapObject? CompanionActor(int map, string key) => CompanionAt(map, key) is { Origin: var origin }
        && CompanionSource(origin, key) is { } source ? ProjectSulik(map, source) : null;

    internal Prototype? PartyActorPrototype(int map, MapObject actor) =>
        CompanionAt(map, actor.Key) is { Origin: var origin } ?
            _areas[origin].Map.Prototypes.FirstOrDefault(p => p.Pid == actor.Header.Pid) : null;

    private (string Key, ActorLocation? Position)? PrepareSulikArrival(ActorLocation destination)
    {
        if (!SulikTravelMap(CurrentMap) || !SulikTravelMap(destination.Map)
            || SulikAt(CurrentMap) is not { Key: var key } || IsDefeated(CurrentMap, key)
            || !SulikCanFollow(key)) return null;
        int? tile = SulikLanding(destination, key);
        return (key, tile is int hex ? destination with { Hex = hex } : null);
    }

    private int? SulikLanding(ActorLocation player, string key)
    {
        var navigation = _areas[player.Map].Doors.NavigationForNpc(player.Elevation, key);
        int preferred = (player.Rotation + 4) % 6;
        return Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(player.Hex, (preferred + d) % 6))
            .FirstOrDefault(h => h is int tile && navigation.Walkable(tile) && !navigation.IsExit(tile) && !navigation.IsHazard(tile));
    }

    private bool SulikCanFollow(string key) => !SulikWaiting(CurrentMap, key) && GlobalValue(398) == 0; // GVAR_PARTY_NO_FOLLOW.

    private void PlaceSulik(int previousMap, string key, ActorLocation position)
    {
        var companion = _companionEquipment[(PrologueWorldMap.Downtown, key)];
        companion.Position = position;
        if (_survivors.Remove((previousMap, key), out SurvivingCritter? health))
            _survivors[(position.Map, key)] = health with
            {
                Map = position.Map, Elevation = position.Elevation, Hex = position.Hex, Rotation = position.Rotation
            };
        if (previousMap != position.Map) _critterRuns.Remove((previousMap, key));
        TempleRevision++;
    }

    private void RememberSulikCombatPosition()
    {
        if (SulikAt(CurrentMap) is not { Key: var key, Equipment: var equipment }) return;
        if (_survivors.TryGetValue((CurrentMap, key), out var survivor))
            equipment.Position = new(CurrentMap, survivor.Elevation, survivor.Hex, survivor.Rotation);
        else if (_defeated.TryGetValue((CurrentMap, key), out var corpse))
            equipment.Position = new(CurrentMap, corpse.Elevation, corpse.Hex, equipment.Position?.Rotation ?? 0);
    }

    private void SulikWalked(ActorLocation player)
    {
        if (player.Map != CurrentMap || _activeFight != null || SulikAt(CurrentMap) is not { Key: var key }
            || IsDefeated(CurrentMap, key) || !SulikCanFollow(key)
            || CompanionActor(CurrentMap, key) is not { } original) return;
        var sulik = EffectiveObject(CurrentMap, original);
        int from = sulik.Header.Tile;
        if (sulik.Header.Elevation != player.Elevation) return;
        int distance = FalloutGrid.Distance(player.Hex, from);
        int followRange = LocalBlock(PrologueWorldMap.Downtown, KlamathSulik.Sid)?.ElementAtOrDefault(KlamathSulik.PartyLocal) switch
        {
            3 => 3, // Node1004
            9 => 9, // Node1006
            _ => 6
        };
        if (distance != 0 && distance <= 3 * followRange / 2) return;
        int preferred = distance == 0 ? (player.Rotation + 4) % 6 : OriginalStraightPath.RotationTo(player.Hex, from);
        var navigation = Current.Doors.NavigationForNpc(player.Elevation, key);
        // Prefer the script's ring around the player. Try nearer reachable rings if doors or walls cut that ring.
        for (int range = distance == 0 ? 1 : followRange; range > 0; range--)
        {
            foreach (int offset in new[] { 0, 1, 5, 2, 4, 3 })
            {
                int target = OriginalPathfinder.TileInDirection(player.Hex, (preferred + offset) % 6, range);
                if (target == player.Hex || target == from || !navigation.Walkable(target) || navigation.IsExit(target) || navigation.IsHazard(target)) continue;
                if (CritterMovePath(sulik, from, target) is not { Length: > 0 } steps) continue;
                var run = new CritterRun(CurrentMap, key, from, steps, distance > 3 * followRange, false);
                int endpoint = run.Tiles()[^1];
                if (endpoint == player.Hex || navigation.IsExit(endpoint) || navigation.IsHazard(endpoint)
                    || distance > 0 && FalloutGrid.Distance(player.Hex, endpoint) >= distance) continue;
                PlaceSulik(CurrentMap, key, player with { Hex = endpoint, Rotation = steps[^1] });
                RecordCritterRun(key, from, steps, run.Running, leavesAtEnd: false);
                return;
            }
        }
    }
}
