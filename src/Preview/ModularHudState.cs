using FalloutRemake.Runtime;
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
        var weapon = fighter?.Weapon ?? _campaign.PlayerWeapon();
        _hud.Modular.SetSession(fighter?.HitPoints ?? _campaign.HitPoints,
            fighter?.EffectiveArmorClass ?? stats.ArmorClass, fighter?.ActionPoints ?? stats.MaxActionPoints,
            fighter?.Stats.MaxActionPoints ?? stats.MaxActionPoints, fighter?.Weapon.Name ?? HandBlowName(hand), weapon.ActionPoints,
            hand == Hand.Left ? "MÃO ESQUERDA · X" : "MÃO DIREITA · X", _combat != null, _combat?.Active?.IsPlayer == true);
        var held = _campaign.Held(hand);
        var item = held == null ? null : _campaign.Carried.FirstOrDefault(i => i.Map == held.Map && i.Source.Key == held.ItemKey);
        _hud.Modular.SetEquippedItem(item == null ? null : InventoryTexture(item.Map, item.Source),
            weapon.Throws ? "ARREMESSO" : weapon.Burst ? "RAJADA" : weapon.UsesAmmo ? "TIRO" : "GOLPE");
    }
}
