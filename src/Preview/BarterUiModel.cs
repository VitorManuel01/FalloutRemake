using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public enum BarterTradeStatus
{
    Ready,
    EmptyOffer,
    InsufficientOffer,
    OverCapacity,
    Refused
}

/// <summary>Single stackable entry displayed in either inventory or offer table inside <see cref="BarterWindow"/>.</summary>
public sealed record BarterItemEntry(
    string Key,
    int Pid,
    string Name,
    string Description,
    int BaseCost,
    long UnitWeight,
    int Quantity,
    bool IsCaps = false,
    Texture2D? Icon = null);

/// <summary>Atomic valuation and carry-weight summary of the current offer tables.</summary>
public sealed record BarterEvaluation(
    int PlayerOfferValue,
    int MerchantOfferValue,
    int EffectivePlayerBarter,
    int EffectiveMerchantBarter,
    bool HasSalesmanPerk,
    double PriceFactor,
    long PlayerWeightDelta,
    long ResultingPlayerWeight,
    int PlayerCapacity,
    BarterTradeStatus Status,
    string Message);

/// <summary>
/// UI-facing Barter contract so <see cref="BarterWindow"/> works standalone now and plugs directly into
/// <c>Runtime/Barter*</c> when merged without UI rework.
/// </summary>
public interface IBarterUiSession
{
    string MerchantName { get; }
    bool CanTrade { get; }
    string? RefusalReason { get; }
    IReadOnlyList<BarterItemEntry> PlayerInventory { get; }
    IReadOnlyList<BarterItemEntry> PlayerOffer { get; }
    IReadOnlyList<BarterItemEntry> MerchantInventory { get; }
    IReadOnlyList<BarterItemEntry> MerchantOffer { get; }
    int PlayerCaps { get; }
    int MerchantCaps { get; }
    long PlayerCurrentWeight { get; }
    int PlayerCapacity { get; }

    int UnitBuyValue(BarterItemEntry item);
    int UnitSellValue(BarterItemEntry item);
    BarterEvaluation Evaluate();
    bool MovePlayerToOffer(string key, int quantity);
    bool ReturnPlayerFromOffer(string key, int quantity);
    bool MoveMerchantToOffer(string key, int quantity);
    bool ReturnMerchantFromOffer(string key, int quantity);
    void ClearOffers();
    BarterEvaluation ConfirmOffer();
}

/// <summary>
/// Fallout 2 CE-aligned Barter session used by <see cref="BarterWindow"/>: evaluates item costs using the
/// player's <c>Barter</c> skill + <c>Salesman</c> perk (+20) vs merchant <c>Barter</c> skill, keeps Caps
/// (<c>PID 41</c>) at 1:1 face value, and enforces atomic <see cref="CarryWeight"/> checks without duplicating or losing items.
/// </summary>
public sealed class PreviewBarterSession : IBarterUiSession
{
    public const int CapsPid = 41;

    private readonly List<BarterItemEntry> _playerInv;
    private readonly List<BarterItemEntry> _playerOffer = new();
    private readonly List<BarterItemEntry> _merchantInv;
    private readonly List<BarterItemEntry> _merchantOffer = new();
    private readonly int _playerBarterBase;
    private readonly int _merchantBarter;
    private readonly int _barterMod;
    private readonly bool _hasSalesmanPerk;
    private readonly long _baseExternalWeight;
    private readonly Action<IReadOnlyList<BarterItemEntry>, IReadOnlyList<BarterItemEntry>>? _onCommitted;

    public string MerchantName { get; }
    public bool CanTrade { get; }
    public string? RefusalReason { get; }
    public int PlayerCapacity { get; }

    public IReadOnlyList<BarterItemEntry> PlayerInventory => _playerInv;
    public IReadOnlyList<BarterItemEntry> PlayerOffer => _playerOffer;
    public IReadOnlyList<BarterItemEntry> MerchantInventory => _merchantInv;
    public IReadOnlyList<BarterItemEntry> MerchantOffer => _merchantOffer;

    public int PlayerCaps => _playerInv.Where(i => i.IsCaps).Sum(i => i.Quantity) + _playerOffer.Where(i => i.IsCaps).Sum(i => i.Quantity);
    public int MerchantCaps => _merchantInv.Where(i => i.IsCaps).Sum(i => i.Quantity) + _merchantOffer.Where(i => i.IsCaps).Sum(i => i.Quantity);

    public long PlayerCurrentWeight => _baseExternalWeight
        + _playerInv.Sum(i => i.UnitWeight * i.Quantity)
        + _playerOffer.Sum(i => i.UnitWeight * i.Quantity);

    public int EffectivePlayerBarter => Math.Clamp(_playerBarterBase + (_hasSalesmanPerk ? 20 : 0), 0, 300);

    public PreviewBarterSession(
        string merchantName,
        IEnumerable<BarterItemEntry> playerItems,
        IEnumerable<BarterItemEntry> merchantItems,
        int playerBarterSkill,
        bool hasSalesmanPerk,
        int merchantBarterSkill,
        long playerNonTradableWeight,
        int playerCapacity,
        int barterMod = 0,
        bool canTrade = true,
        string? refusalReason = null,
        Action<IReadOnlyList<BarterItemEntry>, IReadOnlyList<BarterItemEntry>>? onCommitted = null)
    {
        MerchantName = merchantName;
        _playerInv = playerItems.Where(i => i.Quantity > 0).ToList();
        _merchantInv = merchantItems.Where(i => i.Quantity > 0).ToList();
        _playerBarterBase = Math.Max(0, playerBarterSkill);
        _hasSalesmanPerk = hasSalesmanPerk;
        _merchantBarter = Math.Max(0, merchantBarterSkill);
        _baseExternalWeight = Math.Max(0, playerNonTradableWeight);
        PlayerCapacity = Math.Max(0, playerCapacity);
        _barterMod = barterMod;
        CanTrade = canTrade;
        RefusalReason = refusalReason;
        _onCommitted = onCommitted;
    }

    /// <summary>Reads the canonical Fallout 2 item base cost (big-endian int32 at offset 48 of an Item PRO).</summary>
    public static int ReadPrototypeBaseCost(Prototype? prototype)
    {
        if (prototype == null || prototype.Type != 0 || prototype.RawBytes.Length < 52) return 0;
        int raw = BinaryPrimitives.ReadInt32BigEndian(prototype.RawBytes.AsSpan(48, 4));
        return Math.Max(0, raw);
    }

    /// <summary>
    /// CE <c>barter_compute_value</c> price multiplier applied to merchant goods:
    /// higher player Barter (+ Salesman perk) lowers the merchant's asking price toward 1.0×.
    /// </summary>
    public double MerchantPriceFactor()
    {
        // Classic Fallout 2 formula: 2.0 * (160 + mod) / (160 + playerBarter - merchantBarter), clamped for stability.
        double denom = Math.Max(40.0, 160.0 + EffectivePlayerBarter - _merchantBarter);
        double factor = (160.0 + _barterMod) / denom;
        return Math.Clamp(factor, 0.75, 2.75);
    }

    public int UnitBuyValue(BarterItemEntry item)
    {
        if (item.IsCaps || item.Pid == CapsPid) return 1;
        if (item.BaseCost <= 0) return 0;
        return Math.Max(1, (int)Math.Floor(item.BaseCost * MerchantPriceFactor()));
    }

    public int UnitSellValue(BarterItemEntry item)
    {
        if (item.IsCaps || item.Pid == CapsPid) return 1;
        return Math.Max(0, item.BaseCost);
    }

    public BarterEvaluation Evaluate()
    {
        int playerVal = _playerOffer.Sum(i => UnitSellValue(i) * i.Quantity);
        int merchantVal = _merchantOffer.Sum(i => UnitBuyValue(i) * i.Quantity);
        long outgoing = _playerOffer.Sum(i => i.UnitWeight * i.Quantity);
        long incoming = _merchantOffer.Sum(i => i.UnitWeight * i.Quantity);
        long delta = incoming - outgoing;
        long resulting = PlayerCurrentWeight + delta;
        double factor = MerchantPriceFactor();

        if (!CanTrade)
        {
            return new(playerVal, merchantVal, EffectivePlayerBarter, _merchantBarter, _hasSalesmanPerk, factor,
                delta, resulting, PlayerCapacity, BarterTradeStatus.Refused,
                RefusalReason ?? $"{MerchantName} não está disposto a negociar agora.");
        }
        if (_playerOffer.Count == 0 && _merchantOffer.Count == 0)
        {
            return new(playerVal, merchantVal, EffectivePlayerBarter, _merchantBarter, _hasSalesmanPerk, factor,
                delta, resulting, PlayerCapacity, BarterTradeStatus.EmptyOffer,
                "Selecione itens na sua bolsa ou no estoque do mercador para montar uma proposta.");
        }
        if (resulting > PlayerCapacity)
        {
            return new(playerVal, merchantVal, EffectivePlayerBarter, _merchantBarter, _hasSalesmanPerk, factor,
                delta, resulting, PlayerCapacity, BarterTradeStatus.OverCapacity,
                $"Carga excedida: a troca resultaria em {resulting} lbs (capacidade {PlayerCapacity} lbs).");
        }
        if (playerVal < merchantVal)
        {
            int deficit = merchantVal - playerVal;
            return new(playerVal, merchantVal, EffectivePlayerBarter, _merchantBarter, _hasSalesmanPerk, factor,
                delta, resulting, PlayerCapacity, BarterTradeStatus.InsufficientOffer,
                $"{MerchantName} recusa: faltam ${deficit} em itens ou tampas na sua oferta.");
        }
        string okText = merchantVal == 0
            ? $"Você está oferecendo ${playerVal} como presente para {MerchantName}. Clique em OFFER para confirmar."
            : $"Proposta aceita por {MerchantName} (${playerVal} por ${merchantVal}). Clique em OFFER para concluir.";
        return new(playerVal, merchantVal, EffectivePlayerBarter, _merchantBarter, _hasSalesmanPerk, factor,
            delta, resulting, PlayerCapacity, BarterTradeStatus.Ready, okText);
    }

    public bool MovePlayerToOffer(string key, int quantity) => Transfer(_playerInv, _playerOffer, key, quantity);
    public bool ReturnPlayerFromOffer(string key, int quantity) => Transfer(_playerOffer, _playerInv, key, quantity);
    public bool MoveMerchantToOffer(string key, int quantity) => Transfer(_merchantInv, _merchantOffer, key, quantity);
    public bool ReturnMerchantFromOffer(string key, int quantity) => Transfer(_merchantOffer, _merchantInv, key, quantity);

    public void ClearOffers()
    {
        foreach (BarterItemEntry item in _playerOffer.ToArray()) Transfer(_playerOffer, _playerInv, item.Key, item.Quantity);
        foreach (BarterItemEntry item in _merchantOffer.ToArray()) Transfer(_merchantOffer, _merchantInv, item.Key, item.Quantity);
    }

    public BarterEvaluation ConfirmOffer()
    {
        BarterEvaluation eval = Evaluate();
        if (eval.Status != BarterTradeStatus.Ready) return eval;

        var givenByPlayer = _playerOffer.ToArray();
        var receivedByPlayer = _merchantOffer.ToArray();

        // Atomic swap: move player offer -> merchant inventory, merchant offer -> player inventory.
        foreach (BarterItemEntry item in givenByPlayer)
            MergeInto(_merchantInv, item);
        foreach (BarterItemEntry item in receivedByPlayer)
            MergeInto(_playerInv, item);
        _playerOffer.Clear();
        _merchantOffer.Clear();

        _onCommitted?.Invoke(givenByPlayer, receivedByPlayer);
        return eval with { Message = $"Troca concluída com {MerchantName} (${eval.PlayerOfferValue} por ${eval.MerchantOfferValue})." };
    }

    private static bool Transfer(List<BarterItemEntry> source, List<BarterItemEntry> destination, string key, int quantity)
    {
        if (quantity <= 0) return false;
        int idx = source.FindIndex(i => i.Key == key);
        if (idx < 0) return false;
        BarterItemEntry cur = source[idx];
        int move = Math.Min(quantity, cur.Quantity);
        if (move <= 0) return false;

        if (move == cur.Quantity) source.RemoveAt(idx);
        else source[idx] = cur with { Quantity = cur.Quantity - move };

        MergeInto(destination, cur with { Quantity = move });
        return true;
    }

    private static void MergeInto(List<BarterItemEntry> list, BarterItemEntry incoming)
    {
        int idx = list.FindIndex(i => i.Key == incoming.Key);
        if (idx >= 0) list[idx] = list[idx] with { Quantity = list[idx].Quantity + incoming.Quantity };
        else list.Add(incoming);
    }
}
