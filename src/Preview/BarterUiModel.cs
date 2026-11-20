using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public sealed record BarterItemEntry(
    string Key, int Pid, string Name, string Description, int BaseCost, long UnitWeight, int Quantity, Texture2D? Icon)
{
    public bool IsCaps => Pid == BarterRules.CapsPid;
    public (int, int, long, int) ValueLine => (Pid, BaseCost, UnitWeight, Quantity);
}

public sealed record BarterEvaluation(
    long PlayerOfferValue, long MerchantOfferValue, int EffectivePlayerBarter, int EffectiveMerchantBarter,
    bool HasSalesmanPerk, double PriceFactor, long PlayerWeightDelta, long ResultingPlayerWeight,
    int PlayerCapacity, BarterTradeStatus Status, string Message);

internal sealed class BarterUiSession
{
    private BarterMarket _market;
    private readonly Func<BarterStack, BarterItemEntry> _display;
    private readonly Func<BarterMarket, BarterOffer[], BarterOffer[], BarterTradeStatus> _commit;
    private readonly Func<BarterMarket?> _refresh;
    private readonly List<BarterItemEntry> _playerInv = new(), _playerOffer = new();
    private readonly List<BarterItemEntry> _merchantInv = new(), _merchantOffer = new();

    public BarterUiSession(string merchantName, BarterMarket market, Func<BarterStack, BarterItemEntry> display,
        Func<BarterMarket, BarterOffer[], BarterOffer[], BarterTradeStatus> commit, Func<BarterMarket?> refresh)
    {
        MerchantName = merchantName;
        _market = market;
        _display = display;
        _commit = commit;
        _refresh = refresh;
        Load(market);
    }

    public string MerchantName { get; }
    public bool CanTrade { get; private set; } = true;
    public IReadOnlyList<BarterItemEntry> PlayerInventory => _playerInv;
    public IReadOnlyList<BarterItemEntry> PlayerOffer => _playerOffer;
    public IReadOnlyList<BarterItemEntry> MerchantInventory => _merchantInv;
    public IReadOnlyList<BarterItemEntry> MerchantOffer => _merchantOffer;
    public long PlayerCaps => _playerInv.Concat(_playerOffer).Where(item => item.IsCaps).Sum(item => (long)item.Quantity);
    public long MerchantCaps => _merchantInv.Concat(_merchantOffer).Where(item => item.IsCaps).Sum(item => (long)item.Quantity);
    public long PlayerCurrentWeight => _market.Weight;

    public long UnitBuyValue(BarterItemEntry item) => item.IsCaps ? 1 : _market.Pricing.MerchantValue(item.BaseCost, 0);
    public long UnitSellValue(BarterItemEntry item) => item.IsCaps ? 1 : item.BaseCost;

    public BarterEvaluation Evaluate()
    {
        var quote = BarterRules.Evaluate(_playerOffer.Select(item => item.ValueLine), _merchantOffer.Select(item => item.ValueLine),
            _market.Pricing, _market.Weight, _market.Capacity);
        var status = CanTrade ? quote.Status : BarterTradeStatus.Refused;
        string message = status switch
        {
            BarterTradeStatus.EmptyOffer => "Selecione itens da bolsa ou do estoque para montar uma proposta.",
            BarterTradeStatus.OverCapacity => $"Carga excedida: {quote.ResultingWeight} lbs para uma capacidade de {_market.Capacity} lbs.",
            BarterTradeStatus.InsufficientOffer when _playerOffer.Count == 0 => "Coloque um item ou tampinhas na sua mesa de oferta.",
            BarterTradeStatus.InsufficientOffer => $"Faltam ${quote.MerchantValue - quote.PlayerValue} na sua oferta.",
            BarterTradeStatus.Ready when _merchantOffer.Count == 0 => $"Você está oferecendo um presente para {MerchantName}.",
            BarterTradeStatus.Ready => $"Clique em OFFER para confirmar ${quote.PlayerValue} por ${quote.MerchantValue}.",
            _ => "A troca está indisponível. Volte à conversa para tentar de novo."
        };
        return new(quote.PlayerValue, quote.MerchantValue, _market.PlayerSkill, _market.MerchantSkill, _market.Salesman,
            _market.Pricing.Factor, quote.WeightDelta, quote.ResultingWeight, _market.Capacity, status, message);
    }

    public bool MovePlayerToOffer(string key, int quantity) => CanTrade && Transfer(_playerInv, _playerOffer, key, quantity);
    public bool ReturnPlayerFromOffer(string key, int quantity) => Transfer(_playerOffer, _playerInv, key, quantity);
    public bool MoveMerchantToOffer(string key, int quantity) => CanTrade && Transfer(_merchantInv, _merchantOffer, key, quantity);
    public bool ReturnMerchantFromOffer(string key, int quantity) => Transfer(_merchantOffer, _merchantInv, key, quantity);

    public void ClearOffers()
    {
        foreach (var item in _playerOffer.ToArray()) Transfer(_playerOffer, _playerInv, item.Key, item.Quantity);
        foreach (var item in _merchantOffer.ToArray()) Transfer(_merchantOffer, _merchantInv, item.Key, item.Quantity);
    }

    public BarterEvaluation ConfirmOffer()
    {
        var evaluation = Evaluate();
        if (evaluation.Status != BarterTradeStatus.Ready) return evaluation;

        static BarterOffer[] Offer(List<BarterItemEntry> table) => table.Select(item => new BarterOffer(item.Key, item.Quantity)).ToArray();
        var status = _commit(_market, Offer(_playerOffer), Offer(_merchantOffer));
        if (_refresh() is { } market) Load(market);
        else { ClearOffers(); CanTrade = false; }

        return status == BarterTradeStatus.Ready
            ? evaluation with { Message = $"Troca concluída com {MerchantName} (${evaluation.PlayerOfferValue} por ${evaluation.MerchantOfferValue})." }
            : evaluation with { Status = status, Message = "A oferta mudou. Confira os inventários antes de tentar novamente." };
    }

    private void Load(BarterMarket market)
    {
        _market = market;
        _playerOffer.Clear();
        _merchantOffer.Clear();
        _playerInv.Clear();
        _merchantInv.Clear();
        _playerInv.AddRange(market.Player.Select(_display));
        _merchantInv.AddRange(market.Stock.Select(_display));
    }

    private static bool Transfer(List<BarterItemEntry> from, List<BarterItemEntry> to, string key, int quantity)
    {
        int index = from.FindIndex(item => item.Key == key);
        if (index < 0 || quantity <= 0) return false;
        var item = from[index];
        int moved = Math.Min(quantity, item.Quantity);
        if (moved == item.Quantity) from.RemoveAt(index);
        else from[index] = item with { Quantity = item.Quantity - moved };
        int target = to.FindIndex(entry => entry.Key == key);
        if (target < 0) to.Add(item with { Quantity = moved });
        else to[target] = to[target] with { Quantity = to[target].Quantity + moved };
        return true;
    }
}
