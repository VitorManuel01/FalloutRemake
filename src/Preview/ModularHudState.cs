using System;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using System.Linq;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private void RefreshModularHud()
    {
        if (_campaign == null) return;
        var fighter = _combat?.Get("player");
        var stats = _campaign.PlayerStats();
        Hand hand = fighter == null ? _campaign.ActiveHand : fighter.RightHandActive ? Hand.Right : Hand.Left;
        bool usable = _campaign.HoldsUsableItem(hand);
        var weapon = fighter?.Weapon ?? _campaign.PlayerWeapon();
        bool aimed = !usable && _campaign.UsesAimedMode(hand) && (fighter == null ? WorldSession.CanAimWeapon(stats, weapon) : CombatSession.CanAim(fighter));
        int cost = usable
            ? (fighter != null ? CombatSession.InventoryCost(fighter) : CombatSession.InventoryActionPoints)
            : (fighter != null
                ? CombatSession.AttackCost(fighter, aimed ? HitLocation.Torso : HitLocation.Uncalled)
                : Math.Max(1, weapon.ActionPoints + (aimed ? 1 : 0)));
        string attack = usable ? HandBlowName(hand) : fighter?.Weapon.Name ?? HandBlowName(hand);
        if (aimed && !attack.Contains("mirado") && !attack.Contains("MIRA")) attack += " (mirado)";
        bool combatOpen = _combat != null || _manualTargetMode;
        bool playerTurn = _combat?.Active?.IsPlayer == true || _manualTargetMode;
        PrepareRest();
        _hud.Modular.SetPipBoyAvailable(_campaign.HasPipBoy);
        _hud.Modular.SetSession(fighter?.HitPoints ?? _campaign.HitPoints,
            fighter?.EffectiveArmorClass ?? stats.ArmorClass, fighter?.ActionPoints ?? stats.MaxActionPoints,
            fighter?.Stats.MaxActionPoints ?? stats.MaxActionPoints, attack, cost,
            hand == Hand.Left ? "MÃO ESQUERDA · X" : "MÃO DIREITA · X", combatOpen, playerTurn, aimed);
        var held = _campaign.Held(hand);
        var item = held == null ? null : _campaign.Carried.FirstOrDefault(i => i.Map == held.Map && i.Source.Key == held.ItemKey);
        string equippedMode = usable ? "USAR" : weapon.Throws ? "ARREMESSO" : weapon.Burst ? "RAJADA" : weapon.UsesAmmo ? "TIRO" : "GOLPE";
        if (aimed) equippedMode += " · MIRA";
        _hud.Modular.SetEquippedItem(item == null ? null : InventoryTexture(item.Map, item.Source), equippedMode);
    }
}
