using System;
using System.Linq;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // The monitor is for game events. Inspector summaries and the detailed audit log remain available separately.
    private static string PlayerNavigationMessage(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string[] bookkeeping = { "Personagem no hex", "Caminhando", "Andando", "Parado", "Chegou ao hex", "Caminhada interrompida", "Marcador", "Inspeção", "Percurso", "Modo ", "Grade ", "Câmera", "Seguindo", "Piso ", "Arquitetura", "Mãos:" };
        foreach (string prefix in bookkeeping) if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return "";
        int end = text.IndexOfAny(new[] { '\n', '·' });
        return (end < 0 ? text : text[..end]).Trim();
    }

    private string? PlayerCombatMessage(CombatEvent ev) => ev switch
    {
        AttackResolved hit => (hit.UnderStrength ? "Você não tem força suficiente para usar esta arma direito.\n" : "") + (hit.Hit
            ? $"{CombatName(hit.AttackerId)} acertou {CombatName(hit.TargetId)} e causou {hit.Damage} pontos de dano."
            : $"{CombatName(hit.AttackerId)} errou o ataque contra {CombatName(hit.TargetId)}."),
        WeaponThrown thrown => $"{CombatName(thrown.AttackerId)} arremessou a arma.",
        WeaponLost lost => $"A arma de {CombatName(lost.CombatantId)} explodiu e se perdeu.",
        StrayHit stray => $"O arremesso atingiu {CombatName(stray.TargetId)} e causou {stray.Damage} pontos de dano.",
        WeaponExploded blast => blast.Hits.Length == 0 && blast.Backwash == null ? "A explosão não atingiu ninguém."
            : "A explosão atingiu " + string.Join(", ", blast.Hits.Append(blast.Backwash).OfType<ExplosionHit>().Select(h => $"{CombatName(h.TargetId)} ({h.Damage})")) + ".",
        WeaponReloaded => "Arma recarregada.",
        BurstFired burst => $"{CombatName(burst.AttackerId)} disparou uma rajada.",
        CombatantFleeing fleeing => $"{CombatName(fleeing.CombatantId)} foge.",
        CombatantDisengaged gone => $"{CombatName(gone.CombatantId)} deixou o combate.",
        HealingUsed heal => $"{CombatName(heal.CombatantId)} recuperou {heal.Healed} pontos de vida.",
        CombatantYielded yielded => $"{CombatName(yielded.CombatantId)} se rendeu.",
        CombatantDied died => $"{CombatName(died.CombatantId)} morreu." + (died.Experience > 0 ? $" Você recebeu {died.Experience} pontos de experiência." : ""),
        TrapTriggered trap => TrapCombatText(trap),
        ToxicGooTriggered goo => ToxicGooCombatText(goo),
        PoisonChecked poison => poison.Poisoned ? "Você foi envenenado." : "Você resistiu ao veneno.",
        PoisonDamage poison => $"O veneno causou {poison.Lost} pontos de dano.",
        CriticalHit critical => "Acerto crítico!" + (Conditions(critical.Flags) is { Length: > 0 } effects ? $" {CombatName(critical.TargetId)}: {effects}." : ""),
        CriticalFailure fail when fail.Flags != DamageFlags.None => $"Falha crítica de {CombatName(fail.AttackerId)}: {Conditions(fail.Flags)}.",
        TurnLost lost => $"{CombatName(lost.CombatantId)} perdeu o turno.",
        StoodUp up => $"{CombatName(up.CombatantId)} se levantou.",
        WokeUp woke => $"{CombatName(woke.CombatantId)} recuperou a consciência.",
        CombatLeft => "Você saiu do combate.",
        _ => null // Movement/AP bookkeeping, inventory access and hand/weapon changes already have direct UI feedback.
    };
}
