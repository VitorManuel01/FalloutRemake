using System;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;

namespace FalloutRemake.Preview;

/// <summary>KLA-001 slice 34: a carried item used on scripted scenery (Whiskey Bob's still) and loose MAP items leaving the floor.</summary>
public partial class TemplePreview
{
    private void UseItemOnScenery(PreviewObject obj, CarriedItem item)
    {
        if (_campaign == null) return;
        SceneryItemUse result = _campaign.UseItemOnScenery(item, obj.Source.Key, _walker?.Moving == true);
        foreach (string line in result.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
        NavigationStatus(result.Status switch
        {
            SceneryItemUseStatus.Ready => result.Lines.LastOrDefault() ?? "Nada acontece.",
            SceneryItemUseStatus.Busy => "Aguarde o personagem terminar de caminhar.",
            SceneryItemUseStatus.InCombat => "Não é possível usar itens assim em combate.",
            SceneryItemUseStatus.NoItem => "O item não está mais na bolsa.",
            _ => "Não foi possível usar o item neste objeto.",
        });
        UpdatePlayerOutfit(); RefreshModularHud();
    }

    /// <summary>Loose MAP items whose floor presence changed (picked up or returned) are drawn again from the world.</summary>
    private void RefreshFloorItems()
    {
        if (_campaign == null || _layout == null) return;
        string[] changed = _layout.Objects.Where(o => o.Kind == PreviewKind.Item && _campaign.Current.Items.IsFloorItem(o.Source.Key)
            && o.Hidden != ((_campaign.EffectiveObject(_campaign.CurrentMap, o.Source).Header.Flags & HexNavigation.Hidden) != 0))
            .Select(o => o.Source.Key).ToArray();
        if (changed.Length != 0) ShowWanderers(changed);
    }
}
