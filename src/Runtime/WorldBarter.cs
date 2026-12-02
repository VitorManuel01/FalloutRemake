using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

internal sealed record BarterStack(string Key, int Map, MapObject Source, int Quantity, int Cost, long Weight, string? Owner = null);
internal sealed record BarterOffer(string Key, int Quantity);
internal sealed record BarterMarket(Guid World, int Map, string Merchant, int PlayerSkill, int MerchantSkill, int Modifier,
    bool Salesman, bool MasterTrader, long Weight, int Capacity, BarterStack[] Player, BarterStack[] Stock)
{
    public BarterPricing Pricing => BarterRules.Pricing(PlayerSkill, MerchantSkill, Modifier, MasterTrader);
}

public sealed partial class WorldSession
{
    private const string RpuBarterCheckpointProfile = "rpu-arroyo-barter-v1";
    private const string RpuBridgeMapHash = "B2245C083BE41E7BD8650B735393B90485E188DD30C6906306EE80FED349A0BE";
    private const int CritterBarter = 0x02;
    private const int WornItem = 0x04000000, QueuedItem = 0x2000;

    internal BarterMarket? InspectBarter(string npcKey, bool moving)
    {
        // KLA-001 4b: a Klamath merchant trades from its box while its talk holds the box's goods (CE: talk_p_proc moves
        // them to the merchant before start_gdialog and back after end_dialogue), so only inside that talk.
        MapObject? box = PrologueWorldMap.KlamathMaps.Contains(CurrentMap)
            && Current.Map.AllObjects.FirstOrDefault(o => o.Key == npcKey) is { } speaker ? MerchantBox(Current.Map, speaker) : null;
        bool klamath = PrologueWorldMap.KlamathMaps.Contains(CurrentMap) && ScriptProfile() != null
            && Current.Map.AllObjects.FirstOrDefault(o => o.Key == npcKey) is { } trader
            && Current.Map.ScriptBindings.FirstOrDefault(b => b.Sid == trader.Header.Sid) is { } traderScript
            && KlamathMerchants.RpuPrograms.ContainsKey(traderScript.Program.Path) && ScriptProfile()!.Program(traderScript.Program.Path) != null
            && (box != null || !KlamathMerchants.MerchantBoxes.ContainsKey(traderScript.Program.Path));
        if (CurrentMap is not (4 or 5) && !klamath || moving || InCombat || _steal != null
            || !IsRpuBarterMap(Current.Map) && ScriptProfile() == null) return null;
        if (_talk != null && !_talk.AllowsBarter(npcKey)) return null;
        if (box != null && _talk == null) return null;

        if (BarterMerchant(Current.Map, npcKey) is not { } merchantSource || IsDefeated(CurrentMap, npcKey)) return null;
        var (npc, critter) = merchantSource;
        var actualNpc = EffectiveObject(CurrentMap, npc);
        if (actualNpc.Header.Elevation != Location.Elevation || !HexNavigation.Valid(actualNpc.Header.Tile)
            || FalloutGrid.Distance(Location.Hex, actualNpc.Header.Tile) > 1 || HostileCritter(CurrentMap, actualNpc)
            || CarriedWeight is not long weight)
            return null;

        var equipped = new[] { Held(Hand.Left), Held(Hand.Right), Worn }.OfType<HeldItem>()
            .GroupBy(item => (item.Map, item.ItemKey)).ToDictionary(group => group.Key, group => group.Count());
        var player = Carried.Select(item =>
        {
            int available = item.Quantity - equipped.GetValueOrDefault((item.Map, item.Source.Key));
            // Keep the player's partially loaded ammunition box in its ammo pool.
            if (_ammoDeficits.GetValueOrDefault((item.Map, item.Source.Key)).Player != 0) available--;
            return TradeStack(PlayerBarterKey(item.Map, item.Source.Key), item.Map, item.Source, available);
        }).OfType<BarterStack>().ToArray();

        var own = ContainerContents(npcKey);
        var stock = box == null ? own : own.Concat(ContainerContents(box.Key)).ToArray();
        var owners = stock.Select((item, i) => i < own.Length ? npcKey : box!.Key).ToArray();
        // CE moves everything, the hand item too, to the box after a talk: a merchant whose goods went there holds nothing back.
        string? heldWeapon = box != null && Current.Items.Contents(npcKey).Length == 0 && npc.Inventory.Length > 0 ? null : BarterProtectedWeapon(npc, own);
        string? questCaps = BarterReservedCaps(Current.Map, npc);
        var merchant = stock.Select((item, index) =>
        {
            bool native = item.TransferKey == null;
            if (native && item.Key == questCaps) return null;
            int available = BarterAvailableQuantity(item, heldWeapon);
            // Merchant ammo that has a native partial box requires a separate ammunition-pool transfer.
            if (native && item.Source.Subtype == AmmoPrototypeData.Subtype)
            {
                int box = Box(CurrentMap, item.Source);
                if (box <= 0 || Deficits(CurrentMap, item.Source, box).Container != 0) return null;
            }
            return TradeStack(item.Key, item.SourceMap ?? CurrentMap, item.Source, available) is { } line ? line with { Owner = owners[index] } : null;
        }).OfType<BarterStack>().ToArray();

        var rule = CharacterSkill.Rules[CharacterSkill.Barter];
        int merchantSkill = Math.Min(300, rule.Default + rule.Multiplier * (critter.BaseStat(rule.Stat1) + critter.BonusStat(rule.Stat1))
            + critter.Skill(CharacterSkill.Barter));
        int reaction = _talk?.BarterReaction ?? (questCaps != null ? SavedElder?.Reaction : null)
            ?? ScriptVariable(IntVariableScope.ScriptLocal, 0, CurrentMap, npc.Header.Sid);
        // gdialog_barter(mod) sets the screen's modifier itself (CE gameDialogBarter); the Barter button uses the reaction.
        int modifier = box != null && _talk?.BarterRequest is int requested ? requested : reaction <= -10 ? 25 : reaction > 10 ? -15 : 0;
        return new(TempleToken, CurrentMap, npcKey, Sheet.Skill(CharacterSkill.Barter), merchantSkill, modifier,
            Perks.Has(Perk.Salesman), Perks.Has(Perk.MasterTrader), weight, CarryCapacity, player, merchant);
    }

    private static bool IsRpuBarterMap(MapDocument map) => map.Source switch
    {
        { Path: "maps/arvillag.map", Sha256: ArroyoRewardProfile.RpuMapHash, Size: 410628 } => map.Prefix.Header.MapIndex == 4,
        { Path: "maps/arbridge.map", Sha256: RpuBridgeMapHash, Size: 182188 } => map.Prefix.Header.MapIndex == 5,
        _ => false
    };

    private static (MapObject Npc, CritterPrototypeData Critter)? BarterMerchant(MapDocument map, string npcKey)
    {
        MapObject? npc = map.ObjectLayers.SelectMany(layer => layer.Objects)
            .FirstOrDefault(obj => obj.Key == npcKey && obj.Header.Pid >> 24 == 1);
        if (npc == null || (npc.Header.Flags & HexNavigation.Hidden) != 0
            || !map.ScriptBindings.Any(binding => binding.Sid == npc.Header.Sid)
            || map.Prototypes.FirstOrDefault(item => item.Pid == npc.Header.Pid) is not { Type: 1 } proto)
            return null;

        var critter = CritterPrototypeData.Read(proto);
        return (critter.Flags & CritterBarter) != 0 ? (npc, critter) : null;
    }

    // The hand a fight left (_critterHands) replaces the MAP's: its own item, or none.
    private string? BarterProtectedWeapon(MapObject npc, IEnumerable<ContainerItem> stock) =>
        (_critterHands.TryGetValue((CurrentMap, npc.Key), out string? kept)
            ? npc.Inventory.FirstOrDefault(entry => entry.Object.Key == kept)?.Object.Key
            : npc.Inventory.FirstOrDefault(entry => (entry.Object.Header.Flags & InRightHand) != 0)?.Object.Key)
        ?? stock.FirstOrDefault(item => item.Quantity > 0 && item.Source.Subtype == WeaponPrototypeData.Subtype
            && (item.Source.Header.Flags & HexNavigation.Hidden) == 0)?.Key;

    private static string? BarterReservedCaps(MapDocument map, MapObject npc) =>
        map.Prefix.Header.MapIndex == 4 && ArroyoElderSource.Match(map)?.Key == npc.Key
            ? new ArroyoElderQuestProfile(map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash).CapsItemKey
            : null;

    private static int BarterAvailableQuantity(ContainerItem item, string? protectedWeapon)
    {
        bool worn = item.TransferKey == null && (item.Source.Header.Flags & WornItem) != 0;
        return item.Quantity - (worn || item.Key == protectedWeapon ? 1 : 0);
    }

    private bool RpuBarterDestination(int map, string owner) => _enteredMaps.Contains(map) && _areas.TryGetValue(map, out var area)
        && IsRpuBarterMap(area.Map) && BarterMerchant(area.Map, owner) != null;

    // Only original merchant items may be granted without an approved dialogue profile.
    // The area checkpoint also verifies the MAP and its dependencies before this validation.
    private void ValidateRpuBarterCheckpoint(SavedScriptWorld saved)
    {
        if (saved.Globals is not { Length: 0 } || saved.MapVariables is not { Length: 0 } || saved.Locals is not { Length: 0 }
            || saved.Granted is not { Length: > 0 } || saved.Taken is not { Length: 0 } || saved.Received is not { Length: 0 }
            || saved.Experience != 0 || saved.SkillPoints is not { Length: CharacterSkill.Count } || saved.SkillPoints.Any(value => value != 0)
            || saved.KnownAreas is not { Length: 0 } || saved.Critters != null || saved.MerchantWeapons != null || saved.MerchantBoxRecipients != null
            || saved.TorrTimer != null || saved.SmileyPosition != null || saved.SmileySkinning || saved.RatCollapse != null)
            throw new InvalidDataException("RPU barter checkpoint contains scripted state.");

        var grants = new HashSet<(int Map, string Key)>();
        foreach (var row in saved.Granted)
        {
            if (row?.Npc == null || row.Created || !_enteredMaps.Contains(row.Map) || !_areas.TryGetValue(row.Map, out var area)
                || !IsRpuBarterMap(area.Map) || BarterMerchant(area.Map, row.Npc) is not { } owner)
                throw new InvalidDataException("RPU barter checkpoint names an unverified merchant.");

            var stock = area.Items.Contents(row.Npc);
            string? key = row.Key ?? area.Items.OwnerInventoryItem(row.Npc, row.Pid)?.Key;
            var item = stock.FirstOrDefault(entry => entry.Key == key && entry.Source.Header.Pid == row.Pid);
            if (item == null || item.Key == BarterReservedCaps(area.Map, owner.Npc)
                || row.Quantity > BarterAvailableQuantity(item, BarterProtectedWeapon(owner.Npc, stock))
                || TradeStack(item.Key, row.Map, item.Source, row.Quantity) == null || !grants.Add((row.Map, item.Key)))
                throw new InvalidDataException("RPU barter checkpoint does not match original merchant stock.");
        }
    }

    private static string PlayerBarterKey(int map, string key) => $"{map}:{key}";

    private BarterStack? TradeStack(string key, int map, MapObject item, int quantity)
    {
        if (quantity <= 0 || InventoryPrototype(map, item) is not { Type: 0, BaseCost: >= 0 } proto
            || (item.Header.Flags & (HexNavigation.Hidden | QueuedItem)) != 0 || (proto.ExtendedFlags & 0x08000000) != 0
            || UnitWeight(map, item) is not long weight) return null;
        long cost = proto.BaseCost.Value;
        if (proto.Subtype == WeaponPrototypeData.Subtype && WeaponLoad(map, item) is { Rounds: > 0 } load)
        {
            if (ItemPrototype(map, load.AmmoPid) is not { Type: 0, Subtype: AmmoPrototypeData.Subtype, BaseCost: >= 0 } ammo)
                return null;
            int box = AmmoPrototypeData.Read(ammo).Quantity;
            if (box <= 0) return null;
            cost += (long)load.Rounds * ammo.BaseCost.Value / box;
        }
        return cost <= int.MaxValue ? new(key, map, item, quantity, (int)cost, weight) : null;
    }

    internal BarterTradeStatus CommitBarter(BarterMarket market, IReadOnlyList<BarterOffer> playerOffer,
        IReadOnlyList<BarterOffer> merchantOffer, bool moving)
    {
        if (market.World != TempleToken || market.Map != CurrentMap || InspectBarter(market.Merchant, moving) is not { } live
            || live.Pricing != market.Pricing || live.Weight != market.Weight || live.Capacity != market.Capacity
            || ResolveBarterOffer(playerOffer, market.Player, live.Player) is not { } given
            || ResolveBarterOffer(merchantOffer, market.Stock, live.Stock) is not { } received)
            return BarterTradeStatus.Refused;

        static IEnumerable<(int, int, long, int)> Lines(BarterStack[] stacks) =>
            stacks.Select(item => (item.Source.Header.Pid, item.Cost, item.Weight, item.Quantity));

        var quote = BarterRules.Evaluate(Lines(given), Lines(received), live.Pricing, live.Weight, live.Capacity);
        if (quote.Status != BarterTradeStatus.Ready) return quote.Status;

        // Goods go to, and come from, the stack's owner: the merchant, or (Klamath) its box, where the talk returns them.
        string destination = live.Stock.Select(s => s.Owner).FirstOrDefault(o => o != null && o != live.Merchant) ?? live.Merchant;
        var incoming = received.Select(item => (Item: item, Stored: StoredAt(item.Owner ?? live.Merchant, item.Key))).ToArray();
        // Resolve all ownership and storage operations before either side changes. Return stock already backed by
        // a stored row to the same source ledger, so selling and buying back never creates a second copy.
        var carried = Carried.ToDictionary(item => PlayerBarterKey(item.Map, item.Source.Key));
        var outgoing = given.Select(item => (Offer: item, Carried: carried[item.Key]))
            .Select(item => (item.Offer, item.Carried,
                OwnStock: item.Carried.Map == CurrentMap && item.Carried.OwnerKey == live.Merchant && item.Carried.Source.Offset >= 0 && Current.Items.IsScriptGrant(item.Carried.Source.Key),
                BoxStock: item.Carried.Map == CurrentMap && item.Carried.OwnerKey == destination && destination != live.Merchant
                    && Current.Items.IsScriptGrant(item.Carried.Source.Key) && item.Carried.Source.Offset == -1)).ToArray();
        foreach (var item in incoming)
            if (item.Stored == null && (Current.Items.IsBoxStock(item.Item.Key)
                    ? Current.Items.BoxStockQuantity(item.Item.Key) < item.Item.Quantity
                    : !Current.Items.CanGrantBarterItem(live.Merchant, item.Item.Source, item.Item.Quantity)))
                return BarterTradeStatus.Refused;

        foreach (var group in outgoing.Where(item => !item.OwnStock && !item.BoxStock).GroupBy(item => item.Carried.Map))
        {
            var ledger = _areas[group.Key].Items;
            var stored = ledger.Stored.Where(row => row.DestinationMap == CurrentMap && row.DestinationOwnerKey == destination)
                .ToDictionary(row => row.ItemKey, StringComparer.Ordinal);
            int removed = incoming.Count(item => item.Stored is { } from && from.Area.Items == ledger && from.Row.Quantity == item.Item.Quantity
                && !group.Any(sale => sale.Carried.Source.Key == from.Row.ItemKey));
            int added = group.Count(item => !stored.ContainsKey(item.Carried.Source.Key));
            if (ledger.Stored.Length + added - removed > ItemTransferSession.MaxUses) return BarterTradeStatus.Refused;
        }
        foreach (var (item, stored) in incoming)
            if (stored is { } row) row.Area.Items.Retrieve(row.Row, item.Quantity);
        foreach (var (offer, item, ownStock, boxStock) in outgoing)
        {
            var ledger = _areas[item.Map].Items;
            if (ownStock) ledger.TakeForScript(item.Source.Key, offer.Quantity);
            else if (boxStock)
            {
                // Selling back what the box's restock made: the units return to its stock row.
                var proto = InventoryPrototype(item.Map, item.Source)!;
                ledger.TakeForScript(item.Source.Key, offer.Quantity);
                ledger.AddBoxStock(destination, item.Source, proto, offer.Quantity);
            }
            else ledger.Store(item.OwnerKey, item.Source.Key, offer.Quantity, CurrentMap, destination);
        }
        foreach (var (item, stored) in incoming)
            if (stored == null)
            {
                string owner = Current.Items.BoxStockOwner(item.Key) ?? live.Merchant;
                if (Current.Items.IsBoxStock(item.Key) && !Current.Items.TakeBoxStock(item.Key, item.Quantity))
                    throw new InvalidDataException("Created stock changed during barter.");
                Current.Items.GrantScriptItem(owner, item.Source, InventoryPrototype(item.Map, item.Source)!, item.Quantity);
            }
        TempleRevision++;
        return BarterTradeStatus.Ready;
    }

    private static BarterStack[]? ResolveBarterOffer(IReadOnlyList<BarterOffer> offer, BarterStack[] before, BarterStack[] live)
    {
        if (offer.Count > live.Length) return null;
        var previous = before.ToDictionary(item => item.Key, StringComparer.Ordinal);
        var current = live.ToDictionary(item => item.Key, StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<BarterStack>();
        foreach (var row in offer)
        {
            if (row?.Key == null || row.Quantity <= 0 || !keys.Add(row.Key)
                || !previous.TryGetValue(row.Key, out var expected) || !current.TryGetValue(row.Key, out var actual)
                || actual != expected || row.Quantity > actual.Quantity) return null;
            result.Add(actual with { Quantity = row.Quantity });
        }
        return result.ToArray();
    }
}
