using System;
using FalloutRemake.Runtime;

internal static class BarterRulesTests
{
    public static void Run(Action<string, Action> check)
    {
        check("PRL-03 prices the whole merchant offer, with Caps at face value and the CE perk and reaction modifiers", () =>
        {
            const int player = 20, npc = 35;
            var regular = BarterRules.Pricing(player, npc, 0, false);
            var salesman = BarterRules.Pricing(player + 20, npc, 0, false);
            var master = BarterRules.Pricing(player, npc, 0, true);
            var badReaction = BarterRules.Pricing(player, npc, 25, false);
            var quote = BarterRules.Evaluate(new[] { (41, 42, 0L, 12) },
                new[] { (7, 1, 4L, 6), (41, 42, 0L, 3) }, regular, 8, 32);
            if (quote != new BarterQuote(12, 16, 24, 32, BarterTradeStatus.InsufficientOffer)
                || regular.MerchantValue(20, 0) != 43
                || salesman.MerchantValue(20, 0) != 39
                || master.MerchantValue(20, 0) != 32
                || badReaction.MerchantValue(20, 0) != 54
                || BarterRules.Pricing(10, 25, -15, false).MerchantValue(40, 0) != 73)
                throw new InvalidOperationException("Incorrect price, reaction or perk modifier.");
        });

        check("PRL-03 exchanges use net carry weight, accept exact capacity and refuse an empty player offer", () =>
        {
            var given = new[] { (7, 100, 10L, 1) };
            var received = new[] { (4, 10, 15L, 1) };
            var exact = BarterRules.Evaluate(given, received, new(1, 1), 20, 25);
            var heavy = BarterRules.Evaluate(given, received, new(1, 1), 20, 24);
            var free = BarterRules.Evaluate(Array.Empty<(int, int, long, int)>(), new[] { (4, 0, 0L, 1) }, new(1, 1), 20, 25);
            if (exact != new BarterQuote(100, 20, 5, 25, BarterTradeStatus.Ready)
                || heavy.Status != BarterTradeStatus.OverCapacity || free.Status != BarterTradeStatus.InsufficientOffer)
                throw new InvalidOperationException("Incorrect transaction admission.");
        });
    }
}
