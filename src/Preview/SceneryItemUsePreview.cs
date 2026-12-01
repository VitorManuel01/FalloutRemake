using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;

namespace FalloutRemake.Preview;

/// <summary>KLA-001 slice 34: a carried item used on scripted scenery (Whiskey Bob's still, a brahmin's pile) and loose MAP items leaving the floor.</summary>
public partial class TemplePreview
{
    private void UseItemOnScenery(PreviewObject obj, CarriedItem item)
    {
        if (_campaign == null) return;
        SceneryItemUse result = _campaign.UseItemOnScenery(item, obj.Source.Key, _walker?.Moving == true);
        foreach (string line in result.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
        // acbrahmn and Klamath's brahmins: the one given a drink plays its fall (hit from behind, falling down) and then lies down.
        string[] falls = _campaign.TakeBrahminDrinks();
        foreach (string fallen in falls) _brahminFalls[fallen] = new BrahminFall(new[] { "Hit_React", "LayDown" });
        bool brahmin = _campaign.BrahminLying(obj.Source.Key), dung = IsDungKey(obj.Source.Key);
        if (dung) RefreshBrahminDung();
        NavigationStatus(result.Status switch
        {
            SceneryItemUseStatus.Ready when brahmin => falls.Length != 0 ? "O brâmane bebe e cai." : "O brâmane bebe.",
            SceneryItemUseStatus.Ready when dung => "Você remove o esterco com a pá.",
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
