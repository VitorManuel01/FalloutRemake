using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Runtime;

public enum BarterTradeStatus { Ready, EmptyOffer, InsufficientOffer, OverCapacity, Refused }

internal sealed record BarterQuote(long PlayerValue, long MerchantValue, long WeightDelta, long ResultingWeight, BarterTradeStatus Status);

internal readonly record struct BarterPricing(double SkillRatio, double Adjustment)
{
    public double Factor => Adjustment * SkillRatio * 2.0;

    public long MerchantValue(long goods, long caps) =>
        goods == 0 ? caps : checked((long)(Adjustment * (SkillRatio * (goods * 2.0)) + caps));
}

internal static class BarterRules
{
    public const int CapsPid = 41;

    // fallout2-ce inventory.cc: _barter_compute_value. Salesman is already included in skillGetValue.
    public static BarterPricing Pricing(int playerSkill, int merchantSkill, int modifier, bool masterTrader)
    {
        double adjustment = (100.0 + modifier - (masterTrader ? 25 : 0)) * 0.01;
        if (adjustment < 0) adjustment = 0.0099999998;
        return new((160.0 + merchantSkill) / (160.0 + playerSkill), adjustment);
    }

    public static BarterQuote Evaluate(
        IEnumerable<(int Pid, int Cost, long Weight, int Quantity)> player,
        IEnumerable<(int Pid, int Cost, long Weight, int Quantity)> merchant,
        BarterPricing pricing, long currentWeight, int capacity)
    {
        try
        {
            var given = Sum(player);
            var received = Sum(merchant);
            long playerValue = checked(given.Goods + given.Caps);
            long merchantValue = pricing.MerchantValue(received.Goods, received.Caps);
            long delta = checked(received.Weight - given.Weight);
            long weight = checked(currentWeight + delta);
            var status = !given.Any && !received.Any ? BarterTradeStatus.EmptyOffer
                : weight > capacity ? BarterTradeStatus.OverCapacity
                : !given.Any || playerValue < merchantValue ? BarterTradeStatus.InsufficientOffer
                : BarterTradeStatus.Ready;
            return new(playerValue, merchantValue, delta, weight, status);
        }
        catch (OverflowException)
        {
            return new(0, 0, 0, currentWeight, BarterTradeStatus.Refused);
        }
    }

    private static (long Goods, long Caps, long Weight, bool Any) Sum(
        IEnumerable<(int Pid, int Cost, long Weight, int Quantity)> lines)
    {
        long goods = 0, caps = 0, weight = 0;
        bool any = false;
        foreach (var line in lines)
        {
            any = true;
            if (line.Pid == CapsPid) caps = checked(caps + line.Quantity);
            else goods = checked(goods + (long)line.Cost * line.Quantity);
            weight = checked(weight + line.Weight * line.Quantity);
        }
        return (goods, caps, weight, any);
    }
}
