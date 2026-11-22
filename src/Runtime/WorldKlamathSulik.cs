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
    public const int DebtGlobal = 235, PartyLocal = 12;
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
        if (!_companionEquipment.TryAdd((CurrentMap, npc.Key), new(strength))) return;
        foreach (var (entry, prototype) in stock)
        {
            Current.Items.GrantScriptItem(npc.Key, entry.Object, prototype, entry.Quantity);
            Current.Items.Store(npc.Key, entry.Object.Key, entry.Quantity, CurrentMap, CompanionDestination(npc.Key));
        }
    }
}
