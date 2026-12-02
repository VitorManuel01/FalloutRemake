using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// AI audit: Sulik's consumables, from his pinned RPU kcsulik.int (<see cref="KlamathSulik"/>).
/// <list type="bullet">
/// <item>map_update_p_proc @22432: out of combat, idle and in the party, metarule3(109) (the packet's chem_use) picks the
/// threshold: stims_when_hurt_little (1) 60, stims_when_hurt_lots (2) 30, sometimes (3) and anytime (4) 50 (always, 5, and
/// clean, 0, have no branch). At 100 * HP / max HP or less: script global 2 = 1, then the first of Super Stimpak (144),
/// Stimpak (40), Healing Powder (273), Doctor's Bag (91) and First Aid Kit (47) he carries goes to use_obj_on_obj(item,
/// self). Global 2 == 0 (with no combat) only guards the gfade_out/gfade_in around each use (@22572–22590), so here the
/// use comes without a fade. CE runs map_update_p_proc on map entry, every 600 ticks and again after each use
/// (_obj_use_item_on, skillUse), so he goes on using what he carries while he stays at or under the threshold.</item>
/// <item>Node1001 (the party menu's 10001 line, offered below max HP): the same item chain; with none, the better of Doctor
/// and First Aid: roll_vs_skill and critter_heal of 10–25 (5–15), the hour (15 minutes) of game_time_advance only with
/// global 2 == 0 (@43250–43276). Then global 2 = 0 and the reply by HP.</item>
/// <item>use_obj_on_obj on himself (CE _action_use_an_item_on_object → _obj_use_item_on → _protinst_use_item_on): kcsulik
/// has no use_obj_on_p_proc, so a drug takes _protinst_default_use_item → _item_d_take_drug and leaves his bag; a kit runs
/// skillUse with Sulik as the user (the dude's three daily slots, his PRO skill, no Healer, no XP and no time) and runs
/// out on 1 in 10.</item>
/// </list>
/// Not modeled: the drug's non-HP immediate stats (Healing Powder's PE −1), its delayed effects and a withdrawal on Sulik
/// (the healing drugs' addiction chance is read and rolled). In a talk the item's effect lands when the talk ends (CE
/// applies it in the animation callback after the script returns), so Node1001's reply reads the HP from before it. CE
/// spaces the map update's uses by the use animation (anim_busy); the remake runs them back to back and stops at a use
/// that changed nothing (a kit refused for the daily slots), where CE would retry after each animation.
/// </summary>
internal static class KlamathSulikHealing
{
    internal const int HealingFlag = 2, ChemUseRule = 109;
    internal static int Threshold(int chemUse) => chemUse switch { 1 => 60, 2 => 30, 3 or 4 => 50, _ => -1 };
    internal const int CriticalChanceStat = 15, FailHealing = 503, Tired = 590, HealLimb = 521, FailLimb = 526, LimbNames = 530;
    /// <summary>The item chain of map_update_p_proc and Node1001, in the script's order.</summary>
    internal static readonly int[] Items = { 144, 40, 273, 91, 47 };

    /// <summary>CE skillGetValue for a critter without a sheet: default + multiplier * (stat1 + stat2) + the PRO's points.</summary>
    internal static int SkillValue(CritterPrototypeData critter, int skill)
    {
        if (skill < 0 || skill >= CharacterSkill.Count) throw new InvalidDataException("NPC skill outside the table.");
        var rule = CharacterSkill.Rules[skill];
        int Stat(int stat) => stat < 0 ? 0 : critter.BaseStat(stat) + critter.BonusStat(stat);
        return Math.Min(300, rule.Default + rule.Multiplier * (Stat(rule.Stat1) + Stat(rule.Stat2)) + critter.Skill(skill));
    }

    internal static int CriticalChance(CritterPrototypeData critter) => critter.BaseStat(CriticalChanceStat) + critter.BonusStat(CriticalChanceStat);
}

/// <summary>What Sulik's use_obj_on_obj on himself did: the stack it took a unit from (null: none), the HP it heals, the
/// limbs Doctor treated and the skill whose daily slot it stamped (-1: none).</summary>
internal sealed record SulikItemUse(int Pid, CarriedItem? Consumed, int Healed, DamageFlags Treated, int StampedSkill);

public sealed partial class WorldSession
{
    /// <summary>The recruited Sulik of the current map, his PRO and his HP now.</summary>
    private (MapObject Member, Prototype Prototype, int HitPoints, int MaxHitPoints)? SulikHealth()
    {
        if (SulikAt(CurrentMap) is not { Key: var key } || PartyMembers().FirstOrDefault(m => m.Key == key) is not { } member
            || (PartyActorPrototype(CurrentMap, member) ?? Current.Map.Prototypes.FirstOrDefault(p => p.Pid == member.Header.Pid)) is not { } prototype)
            return null;
        int max = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        int hp = EffectiveObject(CurrentMap, member).State.GetValueOrDefault("hp", max);
        return (member, prototype, hp, max);
    }

    /// <summary>Sulik's map_update_p_proc (<see cref="KlamathSulikHealing"/>): at his threshold, global 2 = 1 and his items.</summary>
    private void RunSulikMapUpdate()
    {
        for (int guard = 0; guard < 64; guard++)
        {
            if (InCombat || SulikHealth() is not var (member, prototype, hp, max) || max <= 0
                || ScriptProfile()?.Program(KlamathSulik.Program) is not { } program || !KlamathSulik.Verified(program)) return;
            int threshold = KlamathSulikHealing.Threshold(CompanionPacket(CurrentMap, member, prototype)?.ChemUse ?? -1);
            if (threshold < 0 || 100 * hp / max > threshold) return;
            var key = (PrologueWorldMap.Downtown, KlamathSulik.Sid);
            var globals = (_programGlobals.GetValueOrDefault(key) ?? IntDialogueMachine.InitialGlobals(program)).ToArray();
            if (globals.Length <= KlamathSulikHealing.HealingFlag) return;
            globals[KlamathSulikHealing.HealingFlag] = new IntValue(1);
            _programGlobals[key] = globals;
            if (KlamathSulikHealing.Items.FirstOrDefault(pid => SulikBagCount(member.Key, pid) > 0) is not (> 0 and var item)) return;
            var data = CritterPrototypeData.Read(prototype);
            int skill = MedicalKits.For(item) is { } kit ? KlamathSulikHealing.SkillValue(data, kit.Skill) : 0;
            var lines = new List<string>();
            SulikItemUse use = PlanSulikItemUse(member.Key, item, skill, KlamathSulikHealing.CriticalChance(data), ScriptRandom, lines);
            foreach (string line in lines.Where(l => l.Length > 0)) _townsfolkLines.Add((member.Key, line));
            ApplySulikHealing(member.Key, 0, use, mapUpdate: false);
            if (use.Consumed == null && use.Healed == 0 && use.Treated == DamageFlags.None) return;
        }
    }

    /// <summary>The units of a PID in Sulik's bag while he is a companion here; null when he is not.</summary>
    internal int? SulikBagCount(string key, int pid) => SulikAt(CurrentMap)?.Key == key && PartyMembers().Any(m => m.Key == key)
        ? CompanionItems(key).Where(i => i.Source.Header.Pid == pid).Sum(i => i.Quantity) : null;

    /// <summary>
    /// use_obj_on_obj(item, self) for Sulik (<see cref="KlamathSulikHealing"/>): the drug or kit effect, rolled now and applied
    /// with the talk. <paramref name="lines"/> gets the skill.msg lines CE shows for a non-dude user.
    /// </summary>
    internal SulikItemUse PlanSulikItemUse(string key, int pid, int skillValue, int criticalChance, Func<int, int, int> random, List<string> lines)
    {
        if (SulikHealth() is not var (member, _, hp, max) || member.Key != key)
            throw new InvalidDataException("use_obj_on_obj outside the recruited Sulik.");
        CarriedItem stack = CompanionItems(key).Where(i => i.Source.Header.Pid == pid && i.Quantity > 0)
            .OrderBy(i => i.Map).ThenBy(i => i.Source.Key, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new InvalidDataException($"Sulik does not carry PID {pid}.");
        Prototype prototype = _areas[stack.Map].Items.PrototypeOf(stack.Source) ?? throw new InvalidDataException($"PID {pid} has no prototype.");
        if (MedicalKits.Supported(prototype)) return PlanSulikKit(MedicalKits.For(pid)!, stack, member, hp, max, skillValue, criticalChance, random, lines);
        if (prototype is not { Type: 0, Subtype: DrugPrototypeData.Subtype } || !CanRestoreConsumedItem(prototype))
            throw new InvalidDataException($"use_obj_on_obj of PID {pid} outside Sulik's drugs and kits.");

        // _item_d_take_drug: no dose limit holds the healing drugs; _perform_drug_effect, then the addiction roll.
        DrugPrototypeData drug = DrugPrototypeData.Read(prototype);
        int[] stats = drug.Stats, amounts = drug.Immediate;
        int healed = 0, start = 0; bool minimum = false;
        if (stats[0] == DrugPrototypeData.RandomStat) { start = 1; minimum = true; }
        for (int i = start; i < 3; i++)
        {
            if (stats[i] == DrugPrototypeData.UnusedStat) continue;
            int amount = minimum ? random(amounts[i - 1], amounts[i]) : amounts[i];
            minimum = false;
            if (stats[i] == DrugPrototypeData.CurrentHitPoints) healed += amount;
        }
        if (!PlayerAddictedTo(pid)) random(1, 100);
        return new(pid, stack, Math.Clamp(healed, -hp, max - hp), DamageFlags.None, -1);
    }

    // skillUse(Sulik, Sulik, skill, the kit's bonus): the dude's daily slots, the kit's bonus with his critical chance.
    private SulikItemUse PlanSulikKit(MedicalKit kit, CarriedItem stack, MapObject member, int hp, int max, int skillValue,
        int criticalChance, Func<int, int, int> random, List<string> lines)
    {
        string Line(int id) => ScriptProfile()?.GameMessage("skill", id) ?? "";
        long[] uses = UsesOf(kit.Skill);
        if (MedicalRules.FreeSlot(uses, _gameTime) == -1)
        {
            lines.Add(Line(KlamathSulikHealing.Tired + random(0, 2)));
            return new(kit.Pid, null, 0, DamageFlags.None, -1);
        }
        bool criticals = _gameTime / CriticalRules.TicksPerDay >= 1;
        bool Roll(int difficulty)
        {
            int margin = difficulty - random(1, 100);
            if (criticals) random(1, 100);
            return margin >= 0;
        }
        int critical = criticalChance + kit.Bonus, healed = 0; bool stamped = false;
        DamageFlags crippled = _survivors.TryGetValue((CurrentMap, member.Key), out var hurt) ? hurt.Crippled : DamageFlags.None, treated = DamageFlags.None;
        var (min, max4) = MedicalRules.Healing(kit.Skill, 0);
        if (kit.Skill == CharacterSkill.FirstAid)
        {
            if (hp < max)
            {
                if (Roll(skillValue + critical)) { healed = random(min, max4); stamped = true; }
                else lines.Add(Line(KlamathSulikHealing.FailHealing));
            }
        }
        else if (hp < max || (crippled & DamageFlags.Crippled) != 0)
        {
            for (int index = 0; index < MedicalRules.Healable.Length; index++)
            {
                DamageFlags limb = MedicalRules.Healable[index];
                if ((crippled & limb) == 0) continue;
                bool success = Roll(skillValue + critical);
                if (success) { treated |= limb; stamped = true; }
                string prefix = Line(success ? KlamathSulikHealing.HealLimb : KlamathSulikHealing.FailLimb);
                lines.Add(prefix.Replace("%s", Line(KlamathSulikHealing.LimbNames + index), StringComparison.Ordinal));
            }
            if (Roll(skillValue)) { healed = random(min, max4); stamped = true; }
            else lines.Add(Line(KlamathSulikHealing.FailHealing));
        }
        // _protinst_use_item_on: once skillUse went through, the kit runs out on 1 in 10.
        CarriedItem? usedUp = random(1, 10) == 1 ? stack : null;
        return new(kit.Pid, usedUp, Math.Min(healed, max - hp), treated, stamped ? kit.Skill : -1);
    }

    /// <summary>The talk's critter_heal on Sulik and his item use, then map_update_p_proc as _obj_use_item_on runs it.</summary>
    internal void ApplySulikHealing(string key, int healed, SulikItemUse? use, bool mapUpdate = true)
    {
        if (SulikHealth() is not var (member, _, hp, max) || member.Key != key) return;
        int gain = Math.Clamp(healed + (use?.Healed ?? 0), -hp, max - hp);
        DamageFlags treated = use?.Treated ?? DamageFlags.None;
        var at = (CurrentMap, key);
        if (gain != 0 || treated != DamageFlags.None)
        {
            MapObject now = EffectiveObject(CurrentMap, member);
            SurvivingCritter survivor = _survivors.GetValueOrDefault(at) ?? new SurvivingCritter(CurrentMap, key, member.Header.Pid,
                now.Header.Elevation, now.Header.Tile, hp, now.Header.Rotation);
            _survivors[at] = survivor with { HitPoints = hp + gain, Crippled = survivor.Crippled & ~treated };
        }
        if (use?.StampedSkill is int skill and >= 0) MedicalRules.Record(UsesOf(skill), _gameTime);
        if (use?.Consumed is { } stack)
        {
            WorldArea area = _areas[stack.Map];
            StoredItem row = area.Items.Stored.First(r => r.OwnerKey == stack.OwnerKey && r.ItemKey == stack.Source.Key
                && r.DestinationOwnerKey == "party:" + key && r.Quantity > 0);
            area.Items.Retrieve(row, 1);
            if (area.Items.ConsumeCarried(stack.OwnerKey, stack.Source.Key, 1) != ItemUseStatus.Ready)
                throw new InvalidDataException("Sulik's used item could not leave his bag.");
        }
        if (use != null && mapUpdate) RunSulikMapUpdate();
        TempleRevision++;
    }
}
