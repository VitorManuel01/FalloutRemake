using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// CE _combat_ai for a creature with an ai.txt packet, through the session's own preview/execute contract:
/// - flee when crippled as hurt_too_much fears or below min_hp (_ai_run_away), and keep fleeing;
/// - pick the danger (_ai_danger_source: whoHitMe while it lives, then the attackers of itself and its friends);
/// - distance preferences, then _ai_try_attack: approach along the CE pathfinder route to the target's hex, called shots
///   (called_freq, IN 5 on normal difficulty, at any critter), attack while AP last; flee when even point blank the chance is below min_to_hit;
/// - disengage when the danger stands beyond max_dist with no friend near; keep 10 hexes from a friend's corpse whose
///   killer it never saw.
/// - a held weapon: _ai_pick_hit_mode chooses its second mode (a burst) by area_attack_mode, secondary_freq and best_weapon;
///   an unsafe burst (_combat_safety_invalidate_weapon) looks for another weapon; an empty gun reloads from the carried stacks or is put
///   away; a blow it cannot afford falls back to its own blow for the turn (_ai_switch_weapons with nothing else carried).
/// - taunts (_combatai_msg) when it runs away, takes its first step closer and attacks, with CombatSession.Taunts.
/// - weapon choice (_ai_switch_weapons, _ai_search_inven_weap, _ai_best_weapon) from the weapons it carries.
/// - drugs it carries (_ai_check_drugs, chem_use, chem_primary_desire).
/// - items on the ground: weapons and drugs it fetches (_ai_search_environ, _ai_retrieve_object); not ammunition.
/// Flanking and the blocked-shot reposition are the remake's own, only with <see cref="CombatSession.TacticalApproach"/>.
/// </summary>
public static class CombatAi
{
    // _ai_called_shot on normal combat difficulty (easy 7, hard 3; the remake has no difficulty setting yet).
    const int CalledShotIntelligence = 5;
    // critterGetBodyType; ai.txt best_weapon BEST_WEAPON_UNARMED_OVER_THROW (6) and BEST_WEAPON_RANDOM (7); PROTO_ID_FLARE.
    const int BodyBiped = 0, BodyRobotic = 2, BestWeaponUnarmedOverThrow = 6, BestWeaponRandom = 7, FlarePid = 79;

    public static CombatEvent[] TakeTurn(CombatSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        CombatantState actor = session.Active ?? throw new InvalidOperationException("The fight is over.");
        if (actor.PlayerControlled) throw new InvalidOperationException("The player's turns (the dude's and his party's) are never automated.");
        if (actor.Ai is not AiPacket ai) return ProvisionalMeleeBehavior.TakeTurn(session);
        int start = session.Log.Count;
        var turn = new Turn(session, actor, ai);
        turn.Run();
        turn.Rearm();
        if (session.Active == actor) session.Execute(CombatActionProposal.EndTurn(actor.Id));
        return session.Log.Skip(start).ToArray();
    }

    /// <summary>_combatai_rating: the better of Melee Damage and a carried weapon's maximum, plus AC; 0 when dead or out.</summary>
    public static int Rating(CombatantState critter)
    {
        if (!critter.Alive || critter.KnockedOut) return 0;
        int damage = critter.Stats.MeleeDamage;
        if (critter.Weapon.IsItem && damage < critter.Weapon.MaxDamage) damage = critter.Weapon.MaxDamage;
        return damage + critter.EffectiveArmorClass;
    }

    // _weapPrefOrderings[best_weapon + 1]: the attack types each best_weapon preference allows (CE ATTACK_TYPE_*).
    static readonly int[][] WeaponPreferences =
    {
        new[] { 4, 3, 2, 1 }, new[] { 4, 3, 2, 1 }, new[] { 2 }, new[] { 2, 4 }, new[] { 4, 2 }, new[] { 4 }, new[] { 1 }, new[] { 1, 3 }, Array.Empty<int>()
    };
    /// <summary>CE _caiHasWeapPrefType.</summary>
    public static bool Prefers(AiPacket ai, WeaponAttackType type) =>
        ai.BestWeapon + 1 is int row and >= 0 && row < WeaponPreferences.Length && WeaponPreferences[row].Contains((int)type);

    // _ai_can_use_weapon (the art check aside): arms that can hold it, the mode's skill at min_to_hit, and best_weapon
    // allowing the weapon's primary attack type.
    static bool CanUseWeapon(CombatantState actor, AiPacket ai, CombatWeapon mode, CombatWeapon primary)
    {
        DamageFlags arms = actor.Conditions & DamageFlags.CrippledArms;
        if (arms == DamageFlags.CrippledArms || arms != 0 && mode.TwoHanded) return false;
        return actor.Stats.Skill(mode.SkillIndex) >= ai.MinToHit && Prefers(ai, primary.AttackType);
    }

    /// <summary>
    /// CE _ai_search_inven_weap: bipeds, robots and PID 0x1000098 only; every carried weapon but the one in the right
    /// hand whose primary AP fit (with the check), that _ai_can_use_weapon allows in its primary mode (arms, art, skill
    /// at min_to_hit, best_weapon) and, ranged, holds rounds or has ammunition that fits (aiHaveAmmo); _ai_best_weapon
    /// keeps the better of each pair in inventory order.
    /// </summary>
    static CarriedWeapon? SearchWeapon(CombatantState actor, AiPacket ai, bool checkActionPoints, Func<CarriedWeapon, CombatWeapon> live,
        Func<CarriedWeapon?, CarriedWeapon, CarriedWeapon?> better)
    {
        if (actor.BodyType is not (BodyBiped or BodyRobotic) && actor.Pid != 0x01000098) return null;
        CarriedWeapon? best = null;
        foreach (CarriedWeapon weapon in actor.CarriedWeapons)
        {
            if (weapon.ItemKey == actor.HeldItemKey || actor.ThrownUnits.GetValueOrDefault(weapon.ItemKey) >= weapon.Quantity) continue;
            if (checkActionPoints && weapon.Primary.ActionPoints > actor.ActionPoints) continue;
            if (!weapon.PrimaryAnimates || !CanUseWeapon(actor, ai, weapon.Primary, weapon.Primary)) continue;
            CombatWeapon loaded = live(weapon);
            if (loaded.AttackType == WeaponAttackType.Ranged && loaded.Rounds == 0 && !CombatSession.AiHasAmmo(actor, loaded)) continue;
            best = better(best, weapon);
        }
        return best;
    }

    /// <summary>
    /// CE _ai_best_weapon (with sfall's average and perk fixes): random under best_weapon random; else each side's
    /// attack type ranks by the packet's preference order (no weapon counts as unarmed within punch reach), a burst that
    /// endangers friends is not ranked, and a hidden item wins at once. Same rank: within 5 points of average damage the
    /// pricier, else the stronger; a flare loses to any weapon; no preference or unarmed-over-throw packets take 5 points
    /// more damage over rank; otherwise the better rank. Explosive radius (more critters struck) is not modeled.
    /// </summary>
    static CarriedWeapon? BetterWeapon(AiPacket ai, CarriedWeapon? first, CarriedWeapon second, Func<CarriedWeapon, CombatWeapon> live,
        bool unarmedReaches, Func<CombatWeapon, bool> unsafeBurst, Func<int, int, int> between)
    {
        if (ai.BestWeapon == BestWeaponRandom) return between(1, 100) <= 50 ? first : second;
        int[] order = ai.BestWeapon + 1 is int row and >= 0 && row < WeaponPreferences.Length ? WeaponPreferences[row] : Array.Empty<int>();
        int Rank(int attackType) { int index = Array.IndexOf(order, attackType); return index < 0 ? 999 : index; }
        (int Rank, int Average, bool Hidden) Weigh(CarriedWeapon weapon)
        {
            CombatWeapon loaded = live(weapon);
            int average = (loaded.MinDamage + loaded.MaxDamage) / 2 * (loaded.WeaponPerk != -1 ? 2 : 1);
            return (unsafeBurst(loaded) ? 999 : Rank((int)loaded.AttackType), average, weapon.Hidden);
        }
        var (rank1, average1, hidden1) = first is null
            ? (unarmedReaches ? Rank((int)WeaponAttackType.Unarmed) : 999, 0, false) : Weigh(first);
        if (hidden1) return first;
        var (rank2, average2, hidden2) = Weigh(second);
        if (hidden2) return second;
        if (rank1 == rank2)
        {
            if (rank1 == 999) return null;
            if (Math.Abs(average2 - average1) <= 5) return second.Cost > (first?.Cost ?? 0) ? second : first;
            return average2 > average1 ? second : first;
        }
        if (first?.Primary.Pid == FlarePid) return second;
        if (second.Primary.Pid == FlarePid && first != null) return first;
        if ((ai.BestWeapon == -1 || ai.BestWeapon >= BestWeaponUnarmedOverThrow) && Math.Abs(average2 - average1) > 5)
            return average2 > average1 ? second : first;
        return rank1 > rank2 ? second : first;
    }

    /// <summary>
    /// The Combat Control "best weapon" button (CE game_dialog: _inven_unwield, then _ai_search_inven_weap with no AP check
    /// and no defender): the best weapon the companion carries, the one in its hand included, or null. With no defender
    /// there is no burst safety check, and having no weapon ranks as unarmed (objectGetDistanceBetween is 0).
    /// </summary>
    public static CarriedWeapon? BestCarriedWeapon(CombatantState actor, AiPacket ai, ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(actor); ArgumentNullException.ThrowIfNull(ai); ArgumentNullException.ThrowIfNull(random);
        string? held = actor.HeldItemKey;
        actor.HeldItemKey = null;
        try
        {
            CombatWeapon Live(CarriedWeapon weapon) => actor.WeaponLoads.GetValueOrDefault(weapon.ItemKey) ?? weapon.Primary;
            return SearchWeapon(actor, ai, checkActionPoints: false, Live,
                (first, second) => BetterWeapon(ai, first, second, Live, unarmedReaches: true, _ => false, random.Between));
        }
        finally { actor.HeldItemKey = held; }
    }

    private sealed class Turn(CombatSession session, CombatantState actor, AiPacket ai)
    {
        // The held weapon while the creature strikes with its own blow this turn; it is still held (CE never unwields then).
        CombatWeapon? _stowed;
        // Put away for good: out of ammunition with nothing to load (_inven_unwield).
        bool _unwielded;
        public void Rearm() { if (_stowed != null && !_unwielded) actor.Weapon = _stowed; _stowed = null; }

        CombatWeapon Natural => actor.NaturalWeapon ?? (actor.Weapon.IsItem ? CombatWeapon.Unarmed() : actor.Weapon);

        // _ai_switch_weapons with no other weapon carried: the creature's own blow when its AP pay for it.
        bool SwitchToNatural()
        {
            CombatWeapon natural = Natural;
            if (actor.Weapon.IsItem) { _stowed ??= actor.Weapon; actor.Weapon = natural; }
            return CombatSession.AttackCost(actor, HitLocation.Uncalled) <= actor.ActionPoints;
        }

        // The held item's other mode with the rounds the item holds.
        void UseMode(bool secondary)
        {
            if (actor.Weapon.IsSecondary == secondary || actor.SecondMode is not { } other || !actor.Weapon.IsItem) return;
            CombatWeapon current = actor.Weapon;
            actor.Weapon = current.UsesAmmo ? other with { Rounds = current.Rounds, AmmoPid = current.AmmoPid, Ammo = current.Ammo } : other;
            actor.SecondMode = current;
        }

        // _ai_can_use_weapon (the art check aside): arms that can hold it, the mode's skill at min_to_hit, and best_weapon
        // allowing the weapon's primary attack type.
        bool CanUse(CombatWeapon mode, CombatWeapon primary) => CanUseWeapon(actor, ai, mode, primary);

        /// <summary>
        /// CE _ai_check_drugs (bipeds): clean packets take nothing. Below max HP x 50% (60% stims_when_hurt_little, 30%
        /// stims_when_hurt_lots) and with 2 AP, the first healing drug in inventory order (Stimpak, Super Stimpak, Healing
        /// Powder) is taken, and the search starts over. With none taken, sometimes (25%) and anytime (75%) every third round
        /// and always (100%) roll d101 under the chance; then the other drugs, chem_primary_desire first, are taken in a
        /// random order (CE keeps 3 of each kind) while 2 AP remain: one for sometimes, two for anytime. Every dose costs 2 AP.
        /// When nothing was taken and the inventory was searched through, or an item it could not reach last turn waits
        /// (aiInfoGetLastItem), a drug on the ground it may use (_ai_search_environ) is fetched and taken. CE takes a weapon
        /// left as the last item as a drug too; here it is only picked up. Misc items on the ground are not sought.
        /// </summary>
        void CheckDrugs()
        {
            const int Clean = 0, HurtLittle = 1, HurtLots = 2, Sometimes = 3, Anytime = 4, Always = 5, Bucket = 3, Dose = 2;
            if (actor.BodyType != BodyBiped) return;
            bool used = false, searched = false;
            CombatGroundItem? last = actor.LastItem is string lastKey ? session.GroundAt(actor.Elevation).FirstOrDefault(g => g.Key == lastKey) : null;
            actor.LastItem = null;
            if (last == null)
            {
                int ratio = 50, chance = 0;
                switch (ai.ChemUse)
                {
                    case Clean: return;
                    case HurtLittle: ratio = 60; break;
                    case HurtLots: ratio = 30; break;
                    case Sometimes: if (session.CombatTurns % 3 == 0) chance = 25; break;
                    case Anytime: if (session.CombatTurns % 3 == 0) chance = 75; break;
                    case Always: chance = 100; break;
                }
                int minHitPoints = actor.Stats.MaxHitPoints * ratio / 100;
                int index = -1;
                while (actor.HitPoints < minHitPoints && actor.ActionPoints >= Dose)
                {
                    index = NextDrug(index);
                    if (index < 0) { searched = true; break; }
                    CombatDrug drug = actor.CarriedDrugs[index];
                    if (!CombatSession.IsHealing(drug.Pid)) continue;
                    used |= Take(drug);
                    index = -1;
                }
                if (!used && chance > 0 && session.Random.Between(0, 100) < chance)
                {
                    searched = false;
                    var primary = new List<CombatDrug>();
                    var secondary = new List<CombatDrug>();
                    for (int i = NextDrug(-1); i >= 0; i = NextDrug(i))
                    {
                        CombatDrug drug = actor.CarriedDrugs[i];
                        if (CombatSession.IsHealing(drug.Pid)) continue;
                        List<CombatDrug> bucket = ai.ChemPrimaryDesire.Contains(drug.Pid) ? primary : secondary;
                        if (bucket.Count < Bucket) bucket.Add(drug);
                    }
                    searched = true;
                    int taken = 0;
                    while (actor.ActionPoints >= Dose)
                    {
                        if (primary.Count == 0 && secondary.Count == 0) break;
                        List<CombatDrug> bucket = primary.Count > 0 ? primary : secondary;
                        int pick = session.Random.Between(0, bucket.Count - 1);
                        CombatDrug drug = bucket[pick];
                        bucket[pick] = bucket[^1];
                        bucket.RemoveAt(bucket.Count - 1);
                        if (drug.Quantity <= 0) continue;
                        bool took = Take(drug);
                        used |= took;
                        if (took) taken++;
                        if (ai.ChemUse == Sometimes || ai.ChemUse == Anytime && taken >= 2) break;
                    }
                }
            }
            if (last == null && (used || !searched)) return;
            do
            {
                last ??= SearchEnviron(DrugType);
                if (last == null) break;
                if (Retrieve(last) is not { } item) break;
                last = null;
                if (item.Drug is not CombatDrug fetched || fetched.Quantity <= 0) break;
                Take(fetched);
            } while (last != null && actor.ActionPoints >= Dose);

            // _inven_find_type from the stack after index: the next stack that still holds a unit.
            int NextDrug(int after)
            {
                for (int i = after + 1; i < actor.CarriedDrugs.Count; i++)
                    if (actor.CarriedDrugs[i].Quantity > 0) return i;
                return -1;
            }

            // itemRemove, _item_d_take_drug (put back when it fails), then 2 AP (all that are left when fewer).
            bool Take(CombatDrug drug)
            {
                drug.Quantity--;
                bool took = session.TakeDrug(actor, drug);
                if (took) { drug.Taken++; session.RecordItemMove(new CritterItemMove(CritterItemMoveKind.Drug, actor.Id, drug.ItemKey, 1)); }
                else drug.Quantity++;
                int spent = Math.Min(Dose, actor.ActionPoints);
                actor.ActionPoints -= spent;
                if (took) session.Report(new CritterTookDrug(actor.Id, drug.ItemKey, drug.Pid, actor.HitPoints, spent));
                return took;
            }
        }

        const int DrugType = 2, WeaponType = 3, AmmoType = 4;
        // CE critterGetKillType for aiCanUseItem: man, woman, child, super mutant, ghoul.
        static bool Humanlike(int killType) => killType is >= 0 and <= 4;

        /// <summary>
        /// CE _ai_search_environ (bipeds): the items on its elevation nearest first, within PE + 5 hexes; the first of the type
        /// it can use: a weapon _ai_can_use_weapon allows in its primary mode, a drug aiCanUseItem allows, or ammunition its
        /// held weapon takes (weaponCanBeReloadedWith: the caliber, and the same kind while it still holds rounds).
        /// </summary>
        CombatGroundItem? SearchEnviron(int itemType)
        {
            if (actor.BodyType != BodyBiped) return null;
            int reach = actor.Perception + 5;
            foreach (CombatGroundItem item in session.GroundAt(actor.Elevation).Select((g, i) => (g, i))
                .OrderBy(x => FalloutGrid.Distance(actor.Hex, x.g.Hex)).ThenBy(x => x.i).Select(x => x.g))
            {
                if (FalloutGrid.Distance(actor.Hex, item.Hex) > reach) break;
                // A party member's find goes to its bag (CE itemAdd: past STAT_CARRY_WEIGHT it stays on the ground).
                if (actor.PartyMember && (!item.PartyPickable || item.Weight is not long weight || actor.CarryRoom is not long room || weight > room
                    || item.Weapon is { } heavy && heavy.Primary.MinStrength > actor.Stats.Special.Strength)) continue;
                bool fits = itemType switch
                {
                    WeaponType => item.Weapon is { } weapon && (actor.Animates?.Invoke(item.AnimationCode, item.PrimaryMode) ?? true)
                        && CanUse(weapon.Primary, weapon.Primary),
                    DrugType => item.Drug != null && CanUseItem(item.Pid),
                    AmmoType => item.Ammo is { } ammo && item.Rounds > 0 && actor.Weapon is { UsesAmmo: true } gun && gun.Pid != FirearmReload.SolarScorcherPid
                        && ammo.Caliber == gun.Caliber && (gun.Rounds == 0 || ammo.Pid == gun.AmmoPid),
                    _ => false
                };
                if (fits) return item;
            }
            return null;
        }

        // CE aiCanUseItem: a chem_primary_desire PID, or a healing drug for a biped man, woman, child, super mutant or ghoul
        // of IN 3 or more at or below max HP x 50% (60%, 30% by chem_use; never when clean).
        bool CanUseItem(int pid)
        {
            if (ai.ChemPrimaryDesire.Contains(pid)) return true;
            if (actor.BodyType != BodyBiped || !Humanlike(actor.KillType) || actor.Stats.Special.Intelligence < 3 || !CombatSession.IsHealing(pid)) return false;
            int ratio = ai.ChemUse switch { 0 => 0, 1 => 60, 2 => 30, _ => 50 };
            return actor.HitPoints <= actor.Stats.MaxHitPoints * ratio / 100;
        }

        /// <summary>
        /// CE _ai_retrieve_object (actionPickUp in combat): it walks toward the item with its AP and stops beside it; beside it
        /// with 3 AP (_check_scenery_ap_cost) it picks the stack up. Out of reach, the item is kept for next turn
        /// (aiInfoSetLastItem) and nothing is returned.
        /// </summary>
        (CarriedWeapon? Weapon, CombatDrug? Drug, CombatAmmo? Ammo)? Retrieve(CombatGroundItem item)
        {
            const int PickUpCost = 3;
            if (FalloutGrid.Distance(actor.Hex, item.Hex) > 1 && !actor.Immobile && PathTo(item.Hex) is { } path && path.Length > 1)
            {
                int length = Math.Min(Math.Min(path.Length - 1, actor.ActionPoints), actor.StepsAffordable(path.Length - 1));
                if (length > 0) session.Execute(CombatActionProposal.MoveAlong(actor.Id, path[..length]));
            }
            if (session.Active != actor || FalloutGrid.Distance(actor.Hex, item.Hex) > 1 || actor.ActionPoints < PickUpCost)
            {
                actor.LastItem = item.Key;
                return null;
            }
            actor.ActionPoints -= PickUpCost;
            if (actor.CarryRoom is long room && item.Weight is long weight) actor.CarryRoom = room - weight;
            session.TakeGround(item, actor.Id);
            session.Report(new CritterPickedUp(actor.Id, item.Key, item.Pid, item.Hex, PickUpCost));
            CarriedWeapon? weapon = item.Weapon is { } w ? w with
            {
                ItemKey = item.Key, Quantity = item.Quantity,
                PrimaryAnimates = actor.Animates?.Invoke(item.AnimationCode, item.PrimaryMode) ?? true,
                SecondaryAnimates = actor.Animates?.Invoke(item.AnimationCode, item.SecondaryMode) ?? true
            } : null;
            // As with its bag's weapons, a companion does not throw (the unit would leave its bag on the ground).
            if (actor.PartyMember && weapon is { SecondaryMode: WeaponAttackMode.Throw }) weapon = weapon with { Secondary = null };
            CombatDrug? drug = item.Drug is { } d ? new CombatDrug(item.Key, d, item.Quantity) : null;
            if (weapon != null) actor.CarriedWeapons = actor.CarriedWeapons.Append(weapon).ToArray();
            if (drug != null) actor.CarriedDrugs = actor.CarriedDrugs.Append(drug).ToArray();
            CombatAmmo? ammo = item.Ammo is { } a ? new CombatAmmo(item.Key, a, item.Rounds) : null;
            if (ammo != null) actor.Ammunition = actor.Ammunition.Append(ammo).ToArray();
            return (weapon, drug, ammo);
        }

        // The held item while the creature strikes with its own blow or holds it.
        CombatWeapon? HeldItem => _stowed ?? (actor.Weapon.IsItem ? actor.Weapon : null);

        static CombatWeapon PrimaryMode(CombatWeapon current, CombatWeapon? other) => !current.IsSecondary || other == null ? current
            : current.UsesAmmo ? other with { Rounds = current.Rounds, AmmoPid = current.AmmoPid, Ammo = current.Ammo } : other;

        // A carried weapon as it is now: the load it kept when the creature let go of it, else the one it started with.
        CombatWeapon Live(CarriedWeapon weapon) => actor.WeaponLoads.GetValueOrDefault(weapon.ItemKey) ?? weapon.Primary;

        /// <summary>
        /// CE _ai_switch_weapons: the best other weapon the creature carries (_ai_search_inven_weap with the AP check) goes
        /// to its right hand (_inven_wield, no AP) with the mode _ai_pick_hit_mode picks; with none, its own blow (the held
        /// item stays in hand); with none carried, one on the ground (_ai_search_environ) is fetched. True when the AP pay for the
        /// attack (CE 0), false otherwise (-1).
        /// </summary>
        bool SwitchWeapons(CombatantState target)
        {
            if (SearchInventoryWeapon(target, checkActionPoints: true) is { } best)
            {
                Wield(best);
                PickHitMode(target);
                return CombatSession.AttackCost(actor, HitLocation.Uncalled) <= actor.ActionPoints;
            }
            if (SearchEnviron(WeaponType) is not { } nearby)
            {
                SwitchToNatural();
                return CombatSession.AttackCost(actor, HitLocation.Uncalled) <= actor.ActionPoints;
            }
            // A weapon on the ground: fetched, wielded; out of reach this turn, the attack waits (CE -1).
            if (Retrieve(nearby) is not { Weapon: { } fetched }) return false;
            Wield(fetched);
            PickHitMode(target);
            return CombatSession.AttackCost(actor, HitLocation.Uncalled) <= actor.ActionPoints;
        }

        void Wield(CarriedWeapon weapon)
        {
            if (HeldItem is { } held && actor.HeldItemKey is string heldKey)
                actor.WeaponLoads[heldKey] = PrimaryMode(held, held.IsSecondary ? actor.SecondMode : null);
            CombatWeapon primary = Live(weapon);
            actor.WeaponLoads.Remove(weapon.ItemKey);
            actor.NaturalWeapon ??= Natural;
            actor.Weapon = primary;
            actor.SecondMode = weapon.Secondary is { } second && primary.UsesAmmo
                ? second with { Rounds = primary.Rounds, AmmoPid = primary.AmmoPid, Ammo = primary.Ammo } : weapon.Secondary;
            actor.SecondModeAnimates = weapon.SecondaryAnimates;
            actor.HeldItemKey = weapon.ItemKey;
            _stowed = null; _unwielded = false;
            session.Report(new CritterWielded(actor.Id, weapon.ItemKey, primary.Pid));
        }

        // _inven_unwield out of ammunition: the gun leaves the hand and keeps its load.
        void Unwield()
        {
            CombatWeapon held = actor.Weapon;
            _unwielded = true; actor.PutAway ??= held;
            if (actor.HeldItemKey is string key)
            {
                actor.WeaponLoads[key] = PrimaryMode(held, held.IsSecondary ? actor.SecondMode : null);
                actor.HeldItemKey = null;
                session.Report(new CritterWielded(actor.Id, null, null));
            }
            actor.Weapon = Natural; actor.SecondMode = null;
        }

        // _ai_search_inven_weap and _ai_best_weapon against the target: the burst safety check and the punch reach.
        CarriedWeapon? SearchInventoryWeapon(CombatantState target, bool checkActionPoints) =>
            SearchWeapon(actor, ai, checkActionPoints, Live, (first, second) => BestWeapon(first, second, target));

        CarriedWeapon? BestWeapon(CarriedWeapon? first, CarriedWeapon second, CombatantState target) =>
            BetterWeapon(ai, first, second, Live, unarmedReaches: Distance(target) <= Natural.Range, live =>
            {
                CombatWeapon held = actor.Weapon;
                actor.Weapon = live;
                try { return session.WeaponEndangersFriends(actor, target); } finally { actor.Weapon = held; }
            }, session.Random.Between);

        /// <summary>
        /// CE _ai_pick_hit_mode for the held weapon: its second mode when area_attack_mode says so (always; sometimes on
        /// 1 in secondary_freq; be_sure, be_careful and be_absolutely_sure at 85, 50 and 95 to hit with a safe burst; without
        /// the key, 1 in secondary_freq for IN below 6 or a target within 10 hexes), best_weapon allows its type, it reaches
        /// and the AP pay for it. A second mode that throws stays unused here (CE throws only with a spare weapon or a failed
        /// IN roll).
        /// </summary>
        void PickHitMode(CombatantState target)
        {
            UseMode(false);
            if (actor.SecondMode is not { } second || second.AttackType == WeaponAttackType.None || !actor.SecondModeAnimates || !CanUse(second, actor.Weapon)) return;
            UseMode(true);
            int SecondChance() => session.AiHitChance(actor, target, HitLocation.Torso);
            bool use = ai.AreaAttackMode switch
            {
                0 => true,
                1 => session.Random.Between(1, ai.SecondaryFrequency) == 1,
                2 => SecondChance() >= 85 && !session.WeaponEndangersFriends(actor, target),
                3 => SecondChance() >= 50 && !session.WeaponEndangersFriends(actor, target),
                4 => SecondChance() >= 95 && !session.WeaponEndangersFriends(actor, target),
                _ => (actor.Stats.Special.Intelligence < 6 || Distance(target) < 10) && session.Random.Between(1, ai.SecondaryFrequency) == 1
            };
            use = use && Prefers(ai, actor.Weapon.AttackType) && Distance(target) <= CombatSession.Range(actor)
                && actor.ActionPoints >= CombatSession.AttackCost(actor, HitLocation.Uncalled) && actor.Weapon.AttackType != WeaponAttackType.Throw;
            if (!use) UseMode(false);
        }

        CombatMovement Movement => session.Movement;
        CombatantState? Player => session.Combatants.FirstOrDefault(c => c.IsPlayer);
        int Distance(CombatantState other) => FalloutGrid.Distance(actor.Hex, other.Hex);
        bool Perceives(CombatantState other) =>
            CritterSight.WithinPerception(actor.Hex, actor.Rotation, false, actor.Perception, other.Hex, inCombat: true, session.SneakOf(other));
        bool Blocked(int hex) => !Movement.Passable(hex, actor) || Movement.IsHazard(hex);
        // _curr_crit_list: the combatants still in the fight's list.
        IEnumerable<CombatantState> InList => session.Combatants.Where(c => c.InFight);

        public void Run()
        {
            if (!actor.Immobile && (actor.Fleeing || (actor.Conditions & (DamageFlags)ai.HurtTooMuch) != 0 || actor.HitPoints < ai.MinHitPoints))
            {
                RunAway(null, actor.Fleeing ? "keeps fleeing" : actor.HitPoints < ai.MinHitPoints ? "below min_hp" : "hurt_too_much");
                return;
            }
            // _ai_check_drugs always returns 0, so the "I need DRUGS" flight never happens.
            CheckDrugs();
            CombatantState? target = DangerSource();
            DistancePreferences(target);
            if (session.Active != actor) return;
            if (target != null) TryAttack(target);
            if (session.Active != actor) return;
            int disengageDistance = actor.Immobile ? Math.Max(ai.MaxDistance, CombatSession.Range(actor)) : ai.MaxDistance;
            if (target != null && target.Alive && actor.ActionPoints != 0 && Distance(target) > disengageDistance)
            {
                if (!actor.Immobile && Corpse() is { } corpse) { MoveAway(corpse, 10); actor.FriendlyDead = null; }
                else if (actor.Immobile || !FindFriend(actor.Perception * 2, 5)) actor.Disengaging = true;
            }
            if (!actor.Immobile && target == null && !actor.PartyMember && actor.WhoHitMe is string danger && session.Get(danger).Alive && actor.DamageTaken > 0)
            {
                if (Corpse() is { } corpse) { MoveAway(corpse, 10); actor.FriendlyDead = null; }
                else RunAway(null, "hit by someone it cannot see");
            }
            if (!actor.Immobile && Corpse() is { } dead)
            {
                MoveAway(dead, 10);
                if (Distance(dead) >= 10) actor.FriendlyDead = null;
            }
            if (!actor.Immobile)
            {
                CombatantState? mate = actor.Team != 0 ? Nearest(c => c.Team == actor.Team && c.WhoHitMe != null) : Player;
                if (target == null && mate != null && Distance(mate) > 5) MoveStepsCloser(mate, Distance(mate) - 5);
                else if (actor.ActionPoints > 0) DistancePreferences(target);
            }
        }

        CombatantState? Corpse() => actor.FriendlyDead is string id ? session.Get(id) : null;

        // _ai_find_nearest_team / _in_combat: nearest other living member of the list that matches.
        CombatantState? Nearest(Func<CombatantState, bool> match) =>
            InList.Where(c => c != actor && c.Alive && match(c)).OrderBy(Distance).FirstOrDefault();

        CombatantState? DangerSource()
        {
            var targets = new CombatantState?[4];
            // A party member (objectIsPartyMember) chooses by its packet's disposition and attack_who.
            bool ignoreFleeing = false;
            int attackWho = -1;
            if (actor.PartyMember)
            {
                // switch (disposition + 1): custom, coward, defensive, aggressive ignore fleeing critters; none and berserk do not.
                ignoreFleeing = ai.Disposition is >= 0 and <= 3 && ai.Distance != AiPacket.Charge;
                attackWho = ai.AttackWho;
                if (attackWho == AiPacket.WhomeverAttackingMe)
                {
                    // CE's improvement: keep the last target while it still attacks the dude, else the nearest that does.
                    bool Valid(CombatantState c) => c.Alive && !c.KnockedOut && c.Team != actor.Team && c.LastTarget == Player?.Id
                        && !(ignoreFleeing && c.Fleeing);
                    if (actor.LastTarget is string last && session.Get(last) is { } kept && Valid(kept)) return kept;
                    foreach (CombatantState c in InList.Where(c => c != actor).OrderBy(Distance))
                        if (Valid(c) && PathTo(c.Hex) != null && session.Preview(CombatActionProposal.Attack(actor.Id, c.Id)).Status
                            is CombatActionStatus.Ready or CombatActionStatus.NoAmmo or CombatActionStatus.OutOfRange) return c;
                }
                else if (attackWho is AiPacket.Strongest or AiPacket.Weakest or AiPacket.Closest) actor.WhoHitMe = null;
            }
            if (actor.WhoHitMe is string id && id != actor.Id)
            {
                CombatantState danger = session.Get(id);
                if (danger.Alive) { if (attackWho == AiPacket.Whomever || attackWho == -1) return danger; }
                else if (danger.Team != actor.Team) targets[0] = Nearest(c => c.Team == danger.Team);
            }
            // aiFindAttackers: the nearest who holds it as its danger, the danger of a friend, an enemy a friend holds as its danger.
            foreach (CombatantState candidate in InList.Where(c => c != actor).OrderBy(Distance))
            {
                if (targets[1] == null && candidate.Alive && candidate.WhoHitMe == actor.Id) { targets[1] = candidate; continue; }
                if (targets[2] == null && candidate.Team == actor.Team && candidate.WhoHitMe is string w && w != actor.Id
                    && session.Get(w) is { Alive: true } enemy && enemy.Team != actor.Team) { targets[2] = enemy; continue; }
                if (targets[3] == null && candidate.Team != actor.Team && candidate.Alive && candidate.WhoHitMe is string v
                    && session.Get(v).Team == actor.Team) targets[3] = candidate;
            }
            if (ignoreFleeing) for (int i = 0; i < targets.Length; i++) if (targets[i]?.Fleeing == true) targets[i] = null;
            // _ai_sort_list_strength sorts the lowest _combatai_rating first and _ai_sort_list_weakness the highest (CE's
            // comparators, kept as they are); the rest by distance.
            IEnumerable<CombatantState> listed = targets.Where(t => t != null).Select(t => t!);
            listed = attackWho == AiPacket.Strongest ? listed.OrderBy(Rating) : attackWho == AiPacket.Weakest ? listed.OrderByDescending(Rating) : listed.OrderBy(Distance);
            foreach (CombatantState candidate in listed)
                if (Perceives(candidate) && (PathTo(candidate.Hex) != null
                    || session.Preview(CombatActionProposal.Attack(actor.Id, candidate.Id)).Status == CombatActionStatus.Ready)) return candidate;
            return null;
        }

        void DistancePreferences(CombatantState? target)
        {
            if (actor.Immobile || actor.ActionPoints <= 0) return;
            switch (ai.Distance)
            {
                case AiPacket.StayClose:
                    if (Player is { } player && actor.WhoHitMe != player.Id && Distance(player) > 5) MoveStepsCloser(player, Distance(player) - 5);
                    break;
                case AiPacket.Charge:
                    if (target != null) MoveStepsCloser(target, actor.ActionPoints, taunt: true);
                    break;
                case AiPacket.Snipe:
                    if (target == null || Distance(target) >= 10) break;
                    int movement = actor.ActionPoints - actor.Weapon.ActionPoints;
                    if (movement <= 0 || movement + Distance(target) - 1 < 5 && Rating(actor) < Rating(target)) MoveAway(target, 10);
                    break;
            }
            // _cai_perform_distance_prefs ends by stepping out of a stronger friend's line of fire, with all its AP.
            if (target != null && !actor.Immobile && session.Active == actor && Retarget(target, actor.Hex) is int aside && aside != actor.Hex)
                Walk(aside, actor.ActionPoints);
        }

        /// <summary>
        /// CE _cai_retargetTileFromFriendlyFire for a move toward <paramref name="tile"/>: the living teammates in the list
        /// whose last target is this one and whose rating is at least the actor's, nearest first; the first whose attack would
        /// strike the actor (<see cref="CombatSession.AttackWouldIntersect"/>; the actor's own hex counts, not the tile) gives
        /// the two hexes beside the tile 60 degrees off its facing, and the unblocked one nearest the tile is taken. IN 0 or
        /// less never retargets. The tile is kept otherwise.
        /// </summary>
        int Retarget(CombatantState target, int tile)
        {
            if (!HexNavigation.Valid(tile) || actor.Stats.Special.Intelligence <= 0) return tile;
            int rating = Rating(actor);
            CombatantState? inLine = InList.Where(c => c.Alive && c.Team == actor.Team && c.LastTarget == target.Id && c != actor && Rating(c) >= rating)
                .OrderBy(c => Distance(c)).FirstOrDefault(c => session.AttackWouldIntersect(c, target, actor));
            if (inLine == null) return tile;
            int best = tile, nearest = int.MaxValue;
            foreach (int beside in new[] { (inLine.Rotation + 1) % 6, (inLine.Rotation + 5) % 6 }.Select(r => OriginalPathfinder.TileInDirection(tile, r, 1)))
            {
                // _obj_blocking_at(nullptr, ...): anything standing there, the actor included.
                if (beside == actor.Hex || !Movement.Passable(beside, actor)) continue;
                int distance = FalloutGrid.Distance(tile, beside);
                if (distance < nearest) (best, nearest) = (beside, distance);
            }
            return best;
        }

        // _ai_try_attack: the held weapon's mode, then up to 10 tries; a missing reach or a blocked line means closing in.
        void TryAttack(CombatantState target)
        {
            if (actor.Team != target.Team) actor.WhoHitMe = target.Id;
            int actionPoints = actor.ActionPoints;
            // Only the first step closer taunts (AI_MESSAGE_TYPE_MOVE).
            bool taunt = true;
            // CE: armed, or a fair fist fight (a biped target that shows no weapon, and punch art), it keeps what it holds
            // unless the mode picked is unsafe (_combat_safety_invalidate_weapon); otherwise it looks for a weapon.
            int targetArt = target.Weapon.IsItem ? target.Weapon.AnimationCode : 0;
            // Standing within its own blast, it keeps the weapon and steps back first (safeDistance, below).
            int safeDistance = 0;
            if (actor.Weapon.IsItem || target.BodyType == BodyBiped && targetArt == 0 && actor.CanPunch)
            {
                if (actor.Weapon.IsItem) PickHitMode(target);
                if (session.WeaponEndangersFriends(actor, target, movesAway: true, out safeDistance)) SwitchWeapons(target);
            }
            else SwitchWeapons(target);
            for (int attempt = 0; attempt < 10 && session.Active == actor; attempt++)
            {
                if (!actor.Alive || (actor.Conditions & (DamageFlags.KnockedOut | DamageFlags.LoseTurn)) != 0) break;
                CombatActionStatus reason = session.Preview(CombatActionProposal.Attack(actor.Id, target.Id)).Status;
                switch (reason)
                {
                    case CombatActionStatus.NoAmmo:
                        // aiHaveAmmo: a stack that fits reloads it; with none, ammunition on the ground is fetched and loaded
                        // (_ai_search_environ, _ai_retrieve_object; out of reach, the attack waits); with none there either,
                        // the gun is put away and another weapon is sought.
                        if (session.AiReload(actor)) break;
                        if (SearchEnviron(AmmoType) is { } lying)
                        {
                            if (Retrieve(lying) is not { Ammo: not null } || !session.AiReload(actor)) return;
                            break;
                        }
                        Unwield(); SwitchWeapons(target);
                        break;
                    case CombatActionStatus.NotEnoughActionPoints:
                    case CombatActionStatus.ArmCrippled:
                        if (!SwitchWeapons(target)) return;
                        break;
                    case CombatActionStatus.AimBlocked:
                        if (actor.Immobile) return;
                        if (session.TacticalApproach && TryRepositionForBlockedShot(target)) break;
                        int beforeBlocked = actor.Hex;
                        if (MoveStepsCloser(target, actor.ActionPoints, taunt) == -1 || actor.Hex == beforeBlocked) return;
                        taunt = false;
                        break;
                    case CombatActionStatus.OutOfRange:
                        if (actor.Immobile) return;
                        if (Accuracy(target, useDistance: false) < ai.MinToHit) { RunAway(target, "cannot possibly hit"); return; }
                        // Unarmed, it first looks for a weapon that reaches; it walks closer without one.
                        if (actor.Weapon.IsItem || !SwitchWeapons(target) || !actor.Weapon.IsItem)
                        {
                            int beforeOutOfRange = actor.Hex;
                            if (MoveStepsCloser(target, actor.ActionPoints, taunt) == -1 || actor.Hex == beforeOutOfRange) return;
                        }
                        taunt = false;
                        break;
                    case CombatActionStatus.Ready:
                        // _ai_try_attack takes the accuracy, then steps back out of its own blast (_ai_move_away; a critter
                        // told to stay gives up) and keeps the accuracy it had.
                        int? heldAccuracy = null;
                        if (safeDistance != 0)
                        {
                            heldAccuracy = Accuracy(target);
                            if (ai.Distance == AiPacket.Stay) return;
                            MoveAway(target, safeDistance);
                            if (session.Active != actor) return;
                        }
                        TryStepToPreAttackCover(target);
                        if (session.Active != actor) return;
                        if ((heldAccuracy ?? Accuracy(target)) < ai.MinToHit)
                        {
                            if (actor.Immobile) return;
                            if (Accuracy(target, useDistance: false) < ai.MinToHit) { RunAway(target, "cannot possibly hit"); return; }
                            int use = 0;
                            if (actionPoints > 0)
                            {
                                if (PathTo(target.Hex) is not { } path) use = actionPoints;
                                else
                                {
                                    int steps = Math.Min(path.Length, actionPoints), index;
                                    for (index = 0; index < steps; index++)
                                    {
                                        use++;
                                        if (Accuracy(target, fromHex: path[index]) >= ai.MinToHit) break;
                                    }
                                    if (index == steps) use = steps;
                                }
                            }
                            int beforeMinHit = actor.Hex;
                            if (MoveStepsCloser(target, use, taunt) == -1 || actor.Hex == beforeMinHit) { RunAway(target, "cannot get closer"); return; }
                            taunt = false;
                        }
                        if (!Attack(target) || actor.ActionPoints < CombatSession.AttackCost(actor, HitLocation.Uncalled))
                        {
                            TrySeekPostAttackCover(target);
                            return;
                        }
                        break;
                    default:
                        // Not enough AP (the natural attack is the only one), or a target the rules refuse.
                        TrySeekPostAttackCover(target);
                        return;
                }
            }
            TrySeekPostAttackCover(target);
        }

        int CoverRank(CoverKind kind) => kind switch
        {
            CoverKind.Corner => 3,
            CoverKind.Half => 2,
            CoverKind.Full => 1,
            _ => 0
        };

        bool CanAttackClearFrom(int fromHex, CombatantState target) =>
            FalloutGrid.Distance(fromHex, target.Hex) <= CombatSession.Range(actor)
            && !session.LineOfFire.BlockedFrom(actor, fromHex, target, out _)
            && !session.DetermineToHit(actor, target, fromHex: fromHex).CoverBlocksShot;

        int PathApCost(int steps) => Math.Max(0, steps * actor.ActionPointsPerHex - actor.FreeMove);

        Dictionary<int, int[]> BfsReachablePaths(int maxSteps)
        {
            var result = new Dictionary<int, int[]>();
            if (maxSteps <= 0) return result;
            var parent = new Dictionary<int, int> { [actor.Hex] = actor.Hex };
            var depth = new Dictionary<int, int> { [actor.Hex] = 0 };
            var queue = new Queue<int>();
            queue.Enqueue(actor.Hex);
            while (queue.TryDequeue(out int current))
            {
                int d = depth[current];
                if (d >= maxSteps) continue;
                for (int dir = 0; dir < 6; dir++)
                {
                    if (FalloutGrid.Neighbor(current, dir) is not int next || parent.ContainsKey(next) || Blocked(next))
                        continue;
                    parent[next] = current;
                    depth[next] = d + 1;
                    var path = new int[d + 1];
                    int cursor = next;
                    for (int i = d; i >= 0; i--)
                    {
                        path[i] = cursor;
                        cursor = parent[cursor];
                    }
                    result[next] = path;
                    queue.Enqueue(next);
                }
            }
            return result;
        }

        bool TryRepositionForBlockedShot(CombatantState target)
        {
            if (actor.Immobile || CombatSession.Range(actor) <= 1 || ai.Distance == AiPacket.Stay || actor.ActionPoints <= 0) return false;
            int maxSteps = actor.StepsAffordable(actor.ActionPoints);
            if (maxSteps <= 0) return false;
            int attackCost = CombatSession.AttackCost(actor, HitLocation.Uncalled);
            var reachable = BfsReachablePaths(maxSteps);
            var best = reachable
                .Where(p => CanAttackClearFrom(p.Key, target) && Accuracy(target, fromHex: p.Key) >= ai.MinToHit)
                .Select(p =>
                {
                    int remainingAp = actor.ActionPoints - PathApCost(p.Value.Length);
                    bool canAttack = remainingAp >= attackCost;
                    int coverScore = session.CoverEnabled
                        ? CoverRank(session.EvaluateCoverBetween(target.Hex, p.Key, actor.Elevation).Kind)
                        : 0;
                    int hitChance = Accuracy(target, fromHex: p.Key);
                    return (Hex: p.Key, Path: p.Value, CanAttack: canAttack, CoverScore: coverScore, Steps: p.Value.Length, HitChance: hitChance);
                })
                .OrderByDescending(c => c.CanAttack)
                .ThenByDescending(c => c.CoverScore)
                .ThenBy(c => c.Steps)
                .ThenByDescending(c => c.HitChance)
                .ThenBy(c => c.Hex)
                .FirstOrDefault();
            if (best.Path == null || best.Path.Length == 0) return false;
            if (session.Execute(CombatActionProposal.MoveAlong(actor.Id, best.Path)).Status != CombatActionStatus.Ready) return false;
            if (session.Active == actor && actor.Weapon.Burst && session.WeaponEndangersFriends(actor, target)) UseMode(false);
            return true;
        }

        void TryStepToPreAttackCover(CombatantState target)
        {
            if (actor.Immobile || !session.CoverEnabled || !actor.Weapon.IsRanged || ai.Distance == AiPacket.Stay || actor.ActionPoints <= 0) return;
            if (session.EvaluateCoverBetween(target.Hex, actor.Hex, actor.Elevation).Kind != CoverKind.None) return;
            int attackCost = CombatSession.AttackCost(actor, HitLocation.Uncalled);
            int attacksNow = actor.ActionPoints / attackCost;
            if (attacksNow <= 0) return;
            int spareAp = actor.ActionPoints - attacksNow * attackCost;
            int maxSteps = Math.Min(3, actor.StepsAffordable(spareAp));
            if (maxSteps <= 0) return;
            var reachable = BfsReachablePaths(maxSteps);
            var best = reachable
                .Where(p => CanAttackClearFrom(p.Key, target) && Accuracy(target, fromHex: p.Key) >= ai.MinToHit)
                .Select(p =>
                {
                    CoverKind cover = session.EvaluateCoverBetween(target.Hex, p.Key, actor.Elevation).Kind;
                    int rank = cover is CoverKind.Half or CoverKind.Corner ? CoverRank(cover) : 0;
                    return (Hex: p.Key, Path: p.Value, Rank: rank, Steps: p.Value.Length, HitChance: Accuracy(target, fromHex: p.Key));
                })
                .Where(c => c.Rank > 0)
                .OrderByDescending(c => c.Rank)
                .ThenBy(c => c.Steps)
                .ThenByDescending(c => c.HitChance)
                .ThenBy(c => c.Hex)
                .FirstOrDefault();
            if (best.Path == null || best.Path.Length == 0) return;
            session.Execute(CombatActionProposal.MoveAlong(actor.Id, best.Path));
            if (actor.Weapon.Burst && session.WeaponEndangersFriends(actor, target)) UseMode(false);
        }

        void TrySeekPostAttackCover(CombatantState target)
        {
            if (actor.Immobile || !session.CoverEnabled || !target.Alive || !actor.Weapon.IsRanged || ai.Distance == AiPacket.Stay) return;
            if (actor.ActionPoints <= 0 || actor.ActionPoints >= CombatSession.AttackCost(actor, HitLocation.Uncalled)) return;
            if (session.EvaluateCoverBetween(target.Hex, actor.Hex, actor.Elevation).Kind != CoverKind.None) return;
            int maxSteps = actor.StepsAffordable(actor.ActionPoints);
            if (maxSteps <= 0) return;
            var reachable = BfsReachablePaths(maxSteps);
            bool needReload = actor.Weapon.UsesAmmo && actor.Weapon.Rounds <= 0;
            var best = reachable
                .Select(p =>
                {
                    CoverKind cover = session.EvaluateCoverBetween(target.Hex, p.Key, actor.Elevation).Kind;
                    int pref = cover switch
                    {
                        CoverKind.Corner => 4,
                        CoverKind.Half => 3,
                        CoverKind.Full => needReload ? 5 : 2,
                        _ => 0
                    };
                    bool inRange = FalloutGrid.Distance(p.Key, target.Hex) <= CombatSession.Range(actor);
                    return (Hex: p.Key, Path: p.Value, Pref: pref, InRange: inRange, Steps: p.Value.Length);
                })
                .Where(c => c.Pref > 0)
                .OrderByDescending(c => c.InRange)
                .ThenByDescending(c => c.Pref)
                .ThenBy(c => c.Steps)
                .ThenBy(c => c.Hex)
                .FirstOrDefault();
            if (best.Path != null && best.Path.Length > 0)
                session.Execute(CombatActionProposal.MoveAlong(actor.Id, best.Path));
        }

        int Accuracy(CombatantState target, bool useDistance = true, int? fromHex = null) =>
            session.AiHitChance(actor, target, HitLocation.Uncalled, fromHex, useDistance);

        // _ai_attack: the plain blow names the torso; _ai_called_shot may aim it.
        bool Attack(CombatantState target) =>
            session.Active == actor
            && session.Execute(CombatActionProposal.Attack(actor.Id, target.Id, CalledShot(target))).Status == CombatActionStatus.Ready;

        // _ai_called_shot: against any critter, the player or not.
        HitLocation CalledShot(CombatantState target)
        {
            if (CombatSession.AttackCost(actor, HitLocation.Head) > actor.ActionPoints || !CombatSession.CanAim(actor)) return HitLocation.Torso;
            if (session.Random.Between(1, ai.CalledFrequency) != 1 || actor.Stats.Special.Intelligence < CalledShotIntelligence) return HitLocation.Torso;
            var location = (HitLocation)session.Random.Between(0, (int)HitLocation.Uncalled);
            return CalledShotChance(target, location) < ai.MinToHit ? HitLocation.Torso : location;
        }

        // CE calls _determine_to_hit(attacker, defender, hitMode, hitLocation) where it expects the location first (bug kept).
        // The hit mode stands for the location: an item's primary mode (2) is the right arm, its secondary (3) the torso, a
        // blow (HIT_MODE_PUNCH, 4) the right leg. The drawn location stands for the hit mode, which picks the weapon
        // (critterGetWeaponForHitMode): right arm, torso and groin (2, 3, 7) the right hand, where a creature holds its item;
        // head, left arm and eyes (0, 1, 6) the empty left hand; legs and uncalled (4, 5, 8) unarmed modes.
        int CalledShotChance(CombatantState target, HitLocation drawn)
        {
            CombatWeapon held = actor.Weapon;
            if (!held.IsItem) return session.AiHitChance(actor, target, HitLocation.RightLeg);
            HitLocation asLocation = held.IsSecondary ? HitLocation.Torso : HitLocation.RightArm;
            if (drawn is HitLocation.RightArm or HitLocation.Torso or HitLocation.Groin) return session.AiHitChance(actor, target, asLocation);
            actor.Weapon = actor.NaturalWeapon ?? CombatWeapon.Unarmed();
            try { return session.AiHitChance(actor, target, asLocation); }
            finally { actor.Weapon = held; }
        }

        /// <summary>The CE pathfinder's route (combat costs) toward a hex, the destination's own blocker ignored; null without one.</summary>
        int[]? PathTo(int hex, Func<int, bool>? blocked = null, bool checkDestination = false) =>
            actor.Immobile ? null : OriginalPathfinder.FindPath(actor.Hex, hex, blocked ?? Blocked, inCombat: true, checkDestination) is { } rotations ? Hexes(rotations) : null;

        int[] Hexes(int[] rotations)
        {
            var hexes = new int[rotations.Length];
            int hex = actor.Hex;
            for (int i = 0; i < rotations.Length; i++) hexes[i] = hex = OriginalPathfinder.TileInDirection(hex, rotations[i], 1);
            return hexes;
        }

        // _ai_move_steps_closer: toward the target's hex; with no way through, the first critter in the way becomes the
        // goal when even stepping past it finds no route (_obj_ai_blocking_at).
        int MoveStepsCloser(CombatantState target, int actionPoints, bool taunt = false)
        {
            if (actor.Immobile || actionPoints <= 0 || ai.Distance == AiPacket.Stay) return -1;
            if (ai.Distance == AiPacket.StayClose && Player is { } player && target != player
                && Distance(player) > 5 && FalloutGrid.Distance(target.Hex, player.Hex) > 5 && Distance(player) + actionPoints > 5) return -1;
            if (Distance(target) <= 1) return -1;
            if (taunt) session.Taunt(actor, AiMessageType.Move);
            if (session.TacticalApproach)
            {
                CombatantState[] allies = InList.Where(c => c != actor && c.Team == actor.Team && c.Alive).ToArray();
                if (allies.Length > 0 && TryFlankingRoute(target, allies, actionPoints)) return 0;
            }
            int goal = target.Hex;
            bool retarget = true;
            if (PathTo(goal) == null)
            {
                int? stepPast = null;
                bool AiBlocked(int hex)
                {
                    if (!Blocked(hex)) return false;
                    if (stepPast == null && Movement.CritterAt(hex, actor) && !NonCritterBlocks(hex)) { stepPast = hex; return false; }
                    return true;
                }
                if (PathTo(goal, AiBlocked) == null && stepPast is int blocker) { goal = blocker; retarget = false; }
            }
            // Toward the target itself, a stronger friend's line of fire moves the goal aside (_cai_retargetTileFromFriendlyFire).
            if (retarget) goal = Retarget(target, goal);
            Walk(goal, actionPoints);
            return 0;
        }

        bool TryFlankingRoute(CombatantState target, CombatantState[] allies, int actionPoints)
        {
            if (actor.Immobile) return false;
            int[]? chosen = null;
            int maxMeleeRing = CombatSession.Range(actor) > 1 ? Math.Min(CombatSession.Range(actor), 4) : 1;
            // Melee creatures already waiting at ring 2 must not pace sideways around ring 2 when ring 1 is full.
            int maxRing = maxMeleeRing > 1 ? Math.Max(maxMeleeRing, 2) : (Distance(target) > 2 ? 2 : 1);
            var candidates = new List<(int Hex, int[] Path, int AdjacentAllies, bool ClearLos, int CoverScore)>();
            for (int ring = 1; ring <= maxRing; ring++)
            {
                int tx = target.Hex % 200, ty = target.Hex / 200;
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (tx + dx is < 0 or >= 200 || ty + dy is < 0 or >= 200) continue;
                        int candidate = (ty + dy) * 200 + tx + dx;
                        if (candidate == actor.Hex || FalloutGrid.Distance(target.Hex, candidate) != ring || Blocked(candidate)) continue;
                        if (PathTo(candidate, checkDestination: true) is not { Length: > 0 } path) continue;
                        int adjacentAllies = allies.Count(a => FalloutGrid.Distance(a.Hex, candidate) <= 1);
                        bool clearLos = CombatSession.Range(actor) <= 1 || CanAttackClearFrom(candidate, target);
                        int coverScore = CombatSession.Range(actor) > 1 && session.CoverEnabled
                            ? CoverRank(session.EvaluateCoverBetween(target.Hex, candidate, actor.Elevation).Kind)
                            : 0;
                        candidates.Add((candidate, path, adjacentAllies, clearLos, coverScore));
                    }
                if (candidates.Count > 0) break;
            }
            if (candidates.Count > 0)
            {
                chosen = candidates
                    .OrderByDescending(c => c.ClearLos)
                    .ThenBy(c => c.Path.Length)
                    .ThenBy(c => c.AdjacentAllies)
                    .ThenByDescending(c => c.CoverScore)
                    .ThenBy(c => c.Hex)
                    .First().Path;
            }
            if (chosen == null || chosen.Length == 0) return false;
            int length = Math.Min(Math.Min(chosen.Length, actionPoints), actor.StepsAffordable(chosen.Length));
            if (length <= 0) return false;
            return session.Execute(CombatActionProposal.MoveAlong(actor.Id, chosen[..length])).Status == CombatActionStatus.Ready;
        }

        // Anything but a critter on the hex: a wall, scenery, a closed door or an exit grid.
        bool NonCritterBlocks(int hex)
        {
            if (!Movement.CritterAt(hex, actor)) return Blocked(hex);
            return Movement.IsHazard(hex) || !Movement.PassableIgnoringCritters(hex, actor);
        }

        // animateMoveObjectToTile: the route to the hex, minus its last step when something stands there, at most the AP given
        // and as many hexes as the AP pay for (crippled legs).
        void Walk(int goal, int actionPoints)
        {
            if (actor.Immobile || PathTo(goal) is not { } path) return;
            int length = path.Length;
            if (Blocked(goal)) length--;
            length = Math.Min(Math.Min(length, actionPoints), actor.StepsAffordable(length));
            if (length > 0) session.Execute(CombatActionProposal.MoveAlong(actor.Id, path[..length]));
        }

        // _ai_run_away: from the danger (the player when none is given), as far as AP allow straight away or 60 degrees aside;
        // beyond max_dist it disengages instead. A runner with nowhere to go stays fleeing (it wants to stop, so the dude may
        // end the fight).
        void RunAway(CombatantState? from, string reason)
        {
            if (actor.Immobile) return;
            from ??= Player;
            if (from == null) return;
            if (Distance(from) >= ai.MaxDistance) { actor.Disengaging = true; return; }
            if (!actor.Fleeing) { actor.Fleeing = true; session.Report(new CombatantFleeing(actor.Id, reason)); }
            if (Away(from, actor.ActionPoints) is int destination)
            {
                // _ai_run_away: the line goes with the run.
                session.Taunt(actor, AiMessageType.Run);
                Walk(destination, actor.ActionPoints);
            }
        }

        // _ai_move_away: only when within the distance; walks at most that many hexes.
        void MoveAway(CombatantState from, int distance)
        {
            if (actor.Immobile || ai.Distance == AiPacket.Stay || Distance(from) > distance) return;
            int actionPoints = Math.Min(actor.ActionPoints, distance);
            if (actionPoints > 0 && Away(from, actionPoints, keepLastTried: true) is int destination) Walk(destination, actionPoints);
        }

        int? Away(CombatantState from, int actionPoints, bool keepLastTried = false)
        {
            int rotation = OriginalStraightPath.RotationTo(from.Hex, actor.Hex), last = -1;
            for (int left = actionPoints; left > 0; left--)
                foreach (int r in new[] { rotation, (rotation + 1) % 6, (rotation + 5) % 6 })
                {
                    last = OriginalPathfinder.TileInDirection(actor.Hex, r, left);
                    if (PathTo(last, checkDestination: true) is { Length: > 0 }) return last;
                }
            // _ai_move_away still walks toward the last hex it tried; the route then fails unless it happens to be open.
            return keepLastTried && last >= 0 ? last : null;
        }

        // _ai_find_friend: a teammate within reach counts; CE asks to close in by a negative distance, which never moves.
        bool FindFriend(int maxDistance, int keep)
        {
            CombatantState? friend = Nearest(c => c.Team == actor.Team);
            if (friend == null || Distance(friend) > maxDistance) return false;
            if (keep > Distance(friend)) MoveStepsCloser(friend, Distance(friend) - keep);
            return true;
        }
    }
}
