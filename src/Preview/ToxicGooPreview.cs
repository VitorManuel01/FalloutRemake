using System;
using System.Linq;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _gooInChecks;
    private ICombatRandom? _gooRandom;

    private bool StepOnGoo()
    {
        if (_campaign?.CurrentMap != PrologueWorldMap.ToxicCaves || InCombat || _test && !_gooInChecks) return false;
        var result = _campaign.EnterGooHex(_gooRandom ??= new SeededCombatRandom((ulong)DateTime.UtcNow.Ticks));
        string[] lines = result.Events.Select(ToxicGooText).OfType<string>().ToArray();
        if (lines.Length > 0)
        {
            NavigationStatus(lines[0] + $" · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP");
            foreach (string line in lines.Skip(1)) _hud.Modular.AppendLog("exploration", line, repeat: true);
        }
        if (!result.Lethal) return false;
        ResetWalker();
        NavigationStatus("A gosma tóxica matou você · prévia reiniciada.");
        GD.Print("TOXIC_GOO_DEATH");
        return true;
    }

    private static string? ToxicGooText(ToxicGooEvent exposure)
    {
        string? message = exposure.MessageId switch
        {
            110 => "Ai, essa gosma queima!",
            130 => "Suas botas derreteram!",
            140 => "Seus pés começam a arder e coçar.",
            150 => "Seus pés ardem e coçam por um instante, depois melhoram.",
            _ => exposure.BootsLost ? "Suas botas derreteram!" : null
        };
        return exposure.Damage > 0 ? $"{message ?? "Gosma tóxica"} (−{exposure.Damage} HP)" : message;
    }

    private string? ToxicGooCombatText(ToxicGooTriggered goo) => ToxicGooText(goo.Exposure) is not { } text ? null
        : goo.CombatantId == "player" ? text : $"{CombatName(goo.CombatantId)}: {text}";
}
