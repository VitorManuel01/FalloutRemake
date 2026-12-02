using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// Mutable state of one participant, changed only by its CombatSession. Id is the source object key for map critters,
/// so presentation and checkpoints keep pointing at the original record. Team 0 is the player's side.
/// </summary>
public sealed class CombatantState
{
    public string Id { get; }
    public string Name { get; }
    public int? Pid { get; }
    /// <summary>The critter's team; a script's critter_add_trait(OBJECT_TEAM_NUM) may change it mid-fight (Smiley's combat_p_proc).</summary>
    public int Team { get; internal set; }
    /// <summary>The dude: experience, perks, poison, sneak, hands and the inventory are his alone.</summary>
    public bool IsPlayer { get; }
    /// <summary>
    /// CMP-001: a party member on the dude's side (team 0) whose turns the player plays by hand (Full Party Control, DEC-011)
    /// instead of CE's combat_ai. It moves, attacks and ends its turn; the dude's own actions (inventory, hands, aim, undo,
    /// leaving the fight) stay his.
    /// </summary>
    public bool PartyMember { get; init; }
    /// <summary>
    /// A party member whose turns CE's combat_ai plays with its AI packet (the companions-by-AI preference, with the
    /// Combat Control the companion's talk sets) instead of the player's hand.
    /// </summary>
    public bool AutoTurns { get; init; }
    /// <summary>The player chooses this combatant's actions: the dude or a party member played by hand.</summary>
    public bool PlayerControlled => IsPlayer || PartyMember && !AutoTurns;
    /// <summary>The dude and his party (CE objectIsPartyMember, the dude included), whoever plays their turns.</summary>
    public bool DudeParty => IsPlayer || PartyMember;
    public int Elevation { get; }
    /// <summary>Effective stats; the player's change only when it puts on or takes off armor in the open inventory.</summary>
    public DerivedCombatStats Stats { get; internal set; }
    public CombatWeapon Weapon { get; internal set; }
    /// <summary>The other hand's blow the player can switch to (bare hands: punch and kick); null when there is none.</summary>
    public CombatWeapon? AlternateWeapon { get; internal set; }
    /// <summary>The player strikes with the right hand (FO2's second item slot) rather than the left.</summary>
    public bool RightHandActive { get; internal set; }
    public int Experience { get; }
    public int Hex { get; internal set; }
    /// <summary>Facing (0 NE … 5 NW): the MAP rotation, then the last step walked or the last target struck, as CE animations leave it.</summary>
    public int Rotation { get; internal set; }
    public int HitPoints { get => _hitPoints; internal set => _hitPoints = Invulnerable && value < _hitPoints ? _hitPoints : value; }
    private int _hitPoints;
    /// <summary>Bloco F #16 (debug god mode, never set in normal play): no source of damage lowers this combatant's HP.</summary>
    internal bool Invulnerable { get; set; }
    public int ActionPoints { get; internal set; }
    /// <summary>
    /// CE critterGetStat(STAT_ARMOR_CLASS): whenever it is not this combatant's turn, its current AP count as AC. Every
    /// round starts by refilling everyone's AP (_combat_set_move_all), so one that has not acted yet defends with all of them.
    /// </summary>
    public int BonusArmorClass => Acting ? 0 : HtHEvade ? 2 * ActionPoints + Stats.Skill(DerivedCombatStats.Unarmed) / 12 : ActionPoints;
    /// <summary>
    /// CE critterGetStat(AC) with the HtH Evade perk: the dude with no weapon in either hand (fist weapons have no weapon
    /// animation) counts its AP twice, plus a twelfth of its Unarmed skill.
    /// </summary>
    private bool HtHEvade => IsPlayer && Stats.Perks.Has(FalloutRemake.Runtime.Perk.HtHEvade) && Weapon.AnimationCode == 0 && (AlternateWeapon?.AnimationCode ?? 0) == 0;
    /// <summary>The Bonus Move perk's free hexes for this turn (CE _combat_free_move, 2 per rank): spent on walking before AP.</summary>
    public int FreeMove { get; internal set; }
    /// <summary>It is this combatant's turn.</summary>
    public bool Acting { get; internal set; }
    /// <summary>Carried healing doses this combatant can take during the fight.</summary>
    public int HealingDoses { get; internal set; }
    /// <summary>KLA-001 slice 31: carried RadAway and Rad-X units the fight may use.</summary>
    public int RadAwayDoses { get; internal set; }
    public int RadXDoses { get; internal set; }
    /// <summary>A creature's held weapon's other attack mode (CE HIT_MODE_RIGHT_WEAPON_SECONDARY), such as a burst; null without one.</summary>
    public CombatWeapon? SecondMode { get; internal set; }
    /// <summary>The creature's own blow (CE HIT_MODE_PUNCH), used when it lets go of its weapon or cannot afford it.</summary>
    public CombatWeapon? NaturalWeapon { get; internal set; }
    /// <summary>The weapon a creature put away out of ammunition (CE _inven_unwield): it keeps its load for the world.</summary>
    public CombatWeapon? PutAway { get; internal set; }
    /// <summary>Carried ammunition, in inventory order (reloads draw from it); the rounds left change as the fight goes.</summary>
    public IReadOnlyList<CombatAmmo> Ammunition { get; internal set; } = Array.Empty<CombatAmmo>();
    /// <summary>
    /// The weapons a creature carries, the held one included, in inventory order (CE _inven_find_type ITEM_TYPE_WEAPON):
    /// what _ai_search_inven_weap picks from when the AI switches weapons.
    /// </summary>
    public IReadOnlyList<CarriedWeapon> CarriedWeapons { get; internal set; } = Array.Empty<CarriedWeapon>();
    /// <summary>The <see cref="CarriedWeapon.ItemKey"/> of the weapon in the creature's right hand (critterGetItem2); null with none.</summary>
    public string? HeldItemKey { get; internal set; }
    /// <summary>The held item when the fight took it in (the world keeps the hand only when the fight changed it).</summary>
    internal string? HeldAtStart { get; set; }
    /// <summary>
    /// A companion played by its packet: the carry weight its bag still takes (CE itemAdd refuses a pick-up past
    /// STAT_CARRY_WEIGHT). Null for everyone else, whose finds the fight does not weigh.
    /// </summary>
    public long? CarryRoom { get; internal set; }
    /// <summary>
    /// _ai_can_use_weapon's art check for the held weapon's other mode: the critter's art has the animation. True when the
    /// world cannot tell.
    /// </summary>
    public bool SecondModeAnimates { get; internal set; } = true;
    /// <summary>Units of carried weapons the creature threw in this fight, by item key (they leave its inventory).</summary>
    internal Dictionary<string, int> ThrownUnits { get; } = new(StringComparer.Ordinal);
    /// <summary>The loads of carried weapons the creature let go of in this fight, by item key, in their primary mode.</summary>
    internal Dictionary<string, CombatWeapon> WeaponLoads { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// The drugs a creature carries, one entry per inventory stack in inventory order (CE _inven_find_type ITEM_TYPE_DRUG):
    /// what _ai_check_drugs takes from.
    /// </summary>
    public IReadOnlyList<CombatDrug> CarriedDrugs { get; internal set; } = Array.Empty<CombatDrug>();
    /// <summary>The map critter's PRO, from which drugs that change its stats recompute them; null for others.</summary>
    public CritterPrototypeData? Prototype { get; init; }
    /// <summary>What drugs taken in this fight added to the stats 0–34 (CE critterSetBonusStat), on top of the PRO.</summary>
    internal int[] DrugBonus { get; } = new int[35];
    /// <summary>Drug effects queued per drug PID (_insert_drug_effect): _drug_effect_allowed counts them.</summary>
    internal Dictionary<int, int> DrugEvents { get; } = new();

    /// <summary>
    /// CE critterSetBonusStat from _perform_drug_effect: current HP heals up to the maximum (critterAdjustHitPoints); poison
    /// and radiation act only on the dude; stats 0–34 add to the bonus and the critter's stats are recomputed from its PRO.
    /// An overdose that would kill is not modeled (no drug a campaign critter carries lowers HP): HP stays at 1 or more.
    /// </summary>
    internal void AdjustDrugStat(int stat, int amount)
    {
        if (stat == DrugPrototypeData.CurrentHitPoints) { HitPoints = Math.Clamp(HitPoints + amount, Math.Min(1, HitPoints), Stats.MaxHitPoints); return; }
        if (stat is < 0 or >= 35 || Prototype == null) return;
        DrugBonus[stat] += amount;
        Stats = DerivedCombatStats.FromCritter(Prototype, DrugBonus);
        HitPoints = Math.Min(HitPoints, Stats.MaxHitPoints);
    }

    /// <summary>
    /// artExists for this critter's art with a weapon's animation code and attack mode (_ai_can_use_weapon), for weapons
    /// it may pick up; null counts every animation as present.
    /// </summary>
    public Func<int, WeaponAttackMode, bool>? Animates { get; internal set; }
    /// <summary>CE aiInfoGetLastItem: the ground item it walked toward but could not reach, sought again next turn.</summary>
    internal string? LastItem { get; set; }

    /// <summary>PRO body type (critterGetBodyType): 0 biped, 1 quadruped, 2 robotic.</summary>
    public int BodyType { get; init; }
    /// <summary>The critter's art has the bare-handed punch (ANIM_THROW_PUNCH with no weapon), which _ai_try_attack checks.</summary>
    public bool CanPunch { get; internal set; } = true;
    /// <summary>
    /// The critter's art has the kick (ANIM_KICK_LEG), which _combat_attack checks before turning a punch into one. Null where
    /// no art index is known (synthetic fights): CE always has its art, so there the 1d4 is not rolled at all.
    /// </summary>
    public bool? CanKick { get; internal set; }
    public LifeStatus Status => HitPoints <= 0 ? LifeStatus.Dead : LifeStatus.Active;
    public bool Alive => Status == LifeStatus.Active;
    /// <summary>Yields when its turn starts at or below half its maximum HP, then takes a Healing Powder (actemvil combat_p_proc; a duel, not a fight to the death).</summary>
    public bool YieldsBelowHalf { get; init; }
    public bool Yielded { get; internal set; }
    /// <summary>A hit on the player may poison it (the radscorpion's zclscorp combat_p_proc, see <see cref="PoisonRules"/>).</summary>
    public bool PoisonsOnHit { get; init; }
    /// <summary>Poison Resistance in percent, for the player (CE poisons only the dude).</summary>
    public int PoisonResistance { get; init; }
    /// <summary>The player's poison, carried into and out of the fight; it acts on every combat round.</summary>
    public PoisonState Poison { get => _poison; init => _poison = value.Valid ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
    private PoisonState _poison;
    internal void SetPoison(PoisonState poison) => _poison = poison;
    /// <summary>Still taking part: alive, not yielded and not gone (disengaged).</summary>
    public bool InFight => Alive && !Yielded && !Disengaged;
    /// <summary>
    /// Actively participating in the battle right now (player, party members, engaged hostiles, or anyone struck).
    /// Passive bystanders (e.g. Arroyo villagers during a Spore Plant fight) and distant unaware critters stay out of
    /// the initiative strip and keep peaceful idle animations until they actually engage or are attacked.
    /// </summary>
    public bool ParticipatingInCombat => InFight && (PlayerControlled || (!Passive && (Team == 0 || Engaging || WhoHitMe != null)) || WhoHitMe != null);
    /// <summary>The ai.txt packet the creature's script gives it (CE combat_ai); null keeps ProvisionalMeleeBehavior.</summary>
    public AiPacket? Ai { get; init; }
    /// <summary>CE combat.whoHitMe: the id of the combatant this one holds as its danger (attacker, retaliation, its own target).</summary>
    public string? WhoHitMe { get; internal set; }
    /// <summary>CE aiInfo lastTarget: whom this combatant attacked last in this fight (_combat_attack sets it).</summary>
    public string? LastTarget { get; internal set; }
    /// <summary>CE maneuvers: engaging (noticed the fight), fleeing (runs every turn), disengaging (leaves at the round's end).</summary>
    public bool Engaging { get; internal set; }
    /// <summary>In the fight but not against the player (a villager, an unprovoked gecko): it neither wakes on sight nor acts until hit.</summary>
    public bool Passive { get; set; }
    public bool Fleeing { get; internal set; }
    public bool Disengaging { get; internal set; }
    /// <summary>Left the fight at a round's end; alive, it stays where it stands.</summary>
    public bool Disengaged { get; internal set; }
    /// <summary>
    /// A critter that cannot walk: its art has no walk animation (Spore Plant, maplnt*.frm without "ab"; CE animation
    /// registration then fails, so the creature never moves). It still turns and attacks within reach.
    /// </summary>
    public bool Immobile { get; internal set; }
    /// <summary>CE CRITTER_NO_KNOCKBACK (0x4000): immune to melee/unarmed/explosive knockback (e.g. Spore Plants).</summary>
    public bool NoKnockback { get; init; }
    /// <summary>A friend's corpse it saw fall without seeing the killer (CE aiInfoGetFriendlyDead): it keeps 10 hexes away.</summary>
    public string? FriendlyDead { get; internal set; }
    /// <summary>CE combat.damageLastTurn: damage taken since the fight began (only the dude's resets each turn).</summary>
    public int DamageTaken { get; internal set; }
    /// <summary>PE as critterGetStat gives it: blindness takes 5, clamped to 1.</summary>
    public int Perception => Math.Max(1, Stats.Special.Perception - ((_conditions & DamageFlags.Blind) != 0 ? 5 : 0));
    public int EffectiveArmorClass => Stats.ArmorClass + BonusArmorClass;
    /// <summary>PRO kill type, which picks the critical table of a non-player defender (0 Man … 18 Big Bad Boss).</summary>
    public int KillType { get => _killType; init => _killType = value is >= 0 and < CriticalRules.KillTypeCount ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
    private readonly int _killType;
    /// <summary>
    /// Lasting results of criticals (CE combat.results): knocked out or down, a lost turn, crippled limbs. Crippled limbs
    /// outlast the fight; the rest end with it.
    /// </summary>
    public DamageFlags Conditions { get => _conditions; init => _conditions = (value & ~DamageFlags.Results) == 0 && (value & DamageFlags.Dead) == 0 ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
    private DamageFlags _conditions;
    internal void SetConditions(DamageFlags conditions) => _conditions = conditions;
    /// <summary>Game time the knockout event fires (meaningful while KnockedOut).</summary>
    public long WakeAt { get; internal set; }
    /// <summary>Woke at the last round's end: outside the turn order until the end of this round (CE _combat_add_noncoms).</summary>
    public bool Rejoining { get; internal set; }
    public bool KnockedOut => (_conditions & DamageFlags.KnockedOut) != 0;
    /// <summary>Knocked down or out (CE _critter_is_prone): +40 to hit it, and standing up costs AP.</summary>
    public bool Prone => (_conditions & (DamageFlags.KnockedOut | DamageFlags.KnockedDown)) != 0;
    public int ActionPointsPerHex => CriticalRules.ActionPointsPerHex(_conditions);
    /// <summary>Hexes of a path this combatant can walk with its AP (crippled legs make each one dearer).</summary>
    public int StepsAffordable(int pathLength) => Math.Min(pathLength, (ActionPoints + FreeMove) / ActionPointsPerHex);

    public CombatantState(string id, string name, int? pid, int team, bool isPlayer, int hex, int elevation, DerivedCombatStats stats,
        CombatWeapon weapon, int hitPoints, int experience = 0, int healingDoses = 0)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Combatant id is required.", nameof(id));
        if (!FalloutRemake.Geometry.HexNavigation.Valid(hex) || elevation is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(hex));
        ArgumentNullException.ThrowIfNull(stats); ArgumentNullException.ThrowIfNull(weapon);
        if (hitPoints < 1 || hitPoints > stats.MaxHitPoints || experience < 0 || healingDoses < 0) throw new ArgumentOutOfRangeException(nameof(hitPoints));
        Id = id; Name = name; Pid = pid; Team = team; IsPlayer = isPlayer; Hex = hex; Elevation = elevation;
        Stats = stats; Weapon = weapon; HitPoints = hitPoints; Experience = experience; ActionPoints = 0; HealingDoses = healingDoses;
        Immobile = pid is int p && ImmobilePids.Contains(p);
    }

    /// <summary>
    /// Fallout 2 critter art base indices (FID &amp; 0xFFF) with no walk animation (*ab.frm) in critter.dat.
    /// In FO2/RPU (CE), animation registration fails for any walk/flee call on these critters so they stay rooted:
    /// 0x3A madegg (Egg), 0x41 maplnt (Spore Plant), 0x5A magun2 (Dual Minigun Turret), 0x65 magunn (Plasma Turret), 0x66 mabos2 (Stationary Boss).
    /// </summary>
    private static readonly HashSet<int> ImmobileArtIndices = new() { 0x3A, 0x41, 0x5A, 0x65, 0x66 };

    /// <summary>Fallout 2 / RPU critter PIDs whose art has no walk animation (permanently immobile).</summary>
    public static readonly IReadOnlySet<int> ImmobilePids = new HashSet<int>
    {
        0x01000010, // Spore Plant (arvillag / wasteland)
        0x010001E1, // Spore Plant variant
        0x01000121, // Egg
        0x010001DD, // Egg variant
        0x010001D6, // Dual Minigun Turret
        0x010001E0, // Plasma Turret
        0x010001E3, // Stationary Boss
    };

    /// <summary>True when a critter FID uses a Fallout 2 art base with no walk (*ab.frm) animation.</summary>
    public static bool IsImmobileArt(int fid) => ((fid >> 24) & 0xFF) == 1 && ImmobileArtIndices.Contains(fid & 0xFFF);

    /// <summary>True when a critter cannot move by PID or by critter art FID (no *ab.frm walk animation in FO2/RPU).</summary>
    public static bool IsImmobile(int? pid, int fid = 0) =>
        (pid is int p && ImmobilePids.Contains(p)) || IsImmobileArt(fid);

    /// <summary>
    /// Map critter: current HP from its serialized instance ("hp"), team and XP from the PRO/instance, its held weapon (the
    /// other mode and carried ammunition with it) or its natural attack.
    /// </summary>
    public const int LongLimbs = 0x2000, NoKnockbackFlag = 0x4000;
    public static CombatantState FromMapCritter(MapObject source, CritterPrototypeData prototype, string name, CombatWeapon? weapon = null, bool poisonsOnHit = false,
        AiPacket? ai = null, CombatWeapon? secondMode = null, IReadOnlyList<CombatAmmo>? ammunition = null)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(prototype);
        if (source.Header.Pid != prototype.Pid) throw new InvalidDataException("Critter instance and prototype differ.");
        var stats = DerivedCombatStats.FromCritter(prototype);
        int hp = source.State.TryGetValue("hp", out int stored) ? stored : stats.MaxHitPoints;
        int team = source.State.TryGetValue("team", out int instanceTeam) ? instanceTeam : prototype.Team;
        if (hp < 1 || hp > stats.MaxHitPoints) throw new InvalidDataException($"Critter {source.Key} has {hp} HP outside 1..{stats.MaxHitPoints}.");
        if (team == 0) throw new InvalidDataException("Team 0 is reserved for the player's side.");
        CombatWeapon natural = CombatWeapon.Unarmed(prototype.DamageType is int type and >= 0 and <= 6 ? (DamageType)type : DamageType.Normal);
        // CE weaponGetRange: a bare-handed critter reaches 2 hexes with CRITTER_LONG_LIMBS (0x2000), else 1.
        if ((prototype.Flags & LongLimbs) != 0) natural = natural with { Range = 2 };
        return new(source.Key, name, prototype.Pid, team, false, source.Header.Tile, source.Header.Elevation, stats, weapon ?? natural,
            hp, prototype.Experience) { Rotation = source.Header.Rotation, PoisonsOnHit = poisonsOnHit, KillType = prototype.KillType, Ai = ai, BodyType = prototype.BodyType,
            Prototype = prototype,
            Immobile = IsImmobile(prototype.Pid, prototype.Fid) || IsImmobile(source.Header.Pid, source.Header.Fid),
            NoKnockback = (prototype.Flags & NoKnockbackFlag) != 0,
            NaturalWeapon = weapon == null ? null : natural, SecondMode = weapon == null ? null : secondMode, Ammunition = ammunition ?? Array.Empty<CombatAmmo>() };
    }

    /// <summary>
    /// A party member joining the dude's fight (team 0, <see cref="PartyMember"/>): its PRO stats and natural blow, HP from
    /// its instance ("hp"), standing at <paramref name="hex"/> on the dude's elevation (CE carries followers along with him).
    /// </summary>
    public static CombatantState FromPartyMember(MapObject source, CritterPrototypeData prototype, string name, int hex, int elevation,
        CombatWeapon? weapon = null, IReadOnlyList<CombatAmmo>? ammunition = null, AiPacket? autoTurns = null)
        => Ally(source, prototype, name, hex, elevation, weapon, ammunition, partyMember: true, ai: autoTurns, autoTurns: autoTurns != null);

    /// <summary>
    /// A script escort on the dude's side (KLA-001: Smiley, whose combat_p_proc sets team 0): the party member's stats,
    /// but its own AI packet plays its turns.
    /// </summary>
    public static CombatantState FromEscort(MapObject source, CritterPrototypeData prototype, string name, int hex, int elevation, AiPacket? ai)
        => Ally(source, prototype, name, hex, elevation, null, null, partyMember: false, ai, autoTurns: false);

    private static CombatantState Ally(MapObject source, CritterPrototypeData prototype, string name, int hex, int elevation,
        CombatWeapon? weapon, IReadOnlyList<CombatAmmo>? ammunition, bool partyMember, AiPacket? ai, bool autoTurns)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(prototype);
        if (source.Header.Pid != prototype.Pid) throw new InvalidDataException("Critter instance and prototype differ.");
        var stats = DerivedCombatStats.FromCritter(prototype);
        int hp = source.State.TryGetValue("hp", out int stored) ? stored : stats.MaxHitPoints;
        if (hp < 1 || hp > stats.MaxHitPoints) throw new InvalidDataException($"Party member {source.Key} has {hp} HP outside 1..{stats.MaxHitPoints}.");
        CombatWeapon natural = CombatWeapon.Unarmed(prototype.DamageType is int type and >= 0 and <= 6 ? (DamageType)type : DamageType.Normal);
        if ((prototype.Flags & LongLimbs) != 0) natural = natural with { Range = 2 };
        return new(source.Key, name, prototype.Pid, 0, false, hex, elevation, stats, weapon ?? natural, hp, prototype.Experience)
        {
            Rotation = source.Header.Rotation, KillType = prototype.KillType, PartyMember = partyMember, AutoTurns = autoTurns, Ai = ai, Ammunition = ammunition ?? Array.Empty<CombatAmmo>(),
            BodyType = prototype.BodyType, Prototype = prototype,
            Immobile = IsImmobile(prototype.Pid, prototype.Fid), NoKnockback = (prototype.Flags & NoKnockbackFlag) != 0,
        };
    }
}

/// <summary>
/// One carried stack of ammunition as reloads see it: CE keeps the top box's rounds and full boxes under it, so a stack is
/// its total rounds ((boxes - 1) x box + top); reloading takes rounds from it until the weapon is full.
/// </summary>
public sealed class CombatAmmo
{
    public string Key { get; }
    public AmmoPrototypeData Data { get; }
    public int Rounds { get; internal set; }
    /// <summary>The rounds the stack held when the fight took it (what it spent is the difference).</summary>
    public int StartRounds { get; }
    public CombatAmmo(string key, AmmoPrototypeData data, int rounds)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Ammunition key is required.", nameof(key));
        Key = key; Data = data ?? throw new ArgumentNullException(nameof(data));
        Rounds = rounds >= 0 ? rounds : throw new ArgumentOutOfRangeException(nameof(rounds));
        StartRounds = rounds;
    }
}

/// <summary>CE weaponAttemptReload and weaponReload, shared by the fight's reload and the world's outside it.</summary>
public static class FirearmReload
{
    public const int SolarScorcherPid = 390;

    /// <summary>
    /// weaponAttemptReload's choice: first a stack of the ammunition loaded last, then, only into an empty weapon, any stack
    /// of its caliber (weaponCanBeReloadedWith); null when the weapon is full or nothing fits. The Solar Scorcher recharges
    /// from light, which is not modeled.
    /// </summary>
    public static CombatAmmo? Source(CombatWeapon weapon, IEnumerable<CombatAmmo> ammo)
    {
        ArgumentNullException.ThrowIfNull(weapon); ArgumentNullException.ThrowIfNull(ammo);
        if (!weapon.UsesAmmo || weapon.Pid == SolarScorcherPid || weapon.Rounds >= weapon.AmmoCapacity) return null;
        bool Fits(CombatAmmo stack) => stack.Rounds > 0 && stack.Data.Caliber == weapon.Caliber && (weapon.Rounds == 0 || stack.Data.Pid == weapon.AmmoPid);
        return ammo.FirstOrDefault(a => a.Data.Pid == weapon.AmmoPid && Fits(a)) ?? ammo.FirstOrDefault(Fits);
    }

    /// <summary>
    /// _intface_item_reload: weaponAttemptReload until the weapon is full or nothing fits. Each stack gives what the weapon
    /// still takes (weaponReload); the weapon's ammunition type becomes the stack's. The rounds taken are listed in order.
    /// </summary>
    public static CombatWeapon Fill(CombatWeapon weapon, IEnumerable<CombatAmmo> ammo, List<(CombatAmmo Stack, int Rounds)> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var stacks = ammo.ToArray();
        while (Source(weapon, stacks) is { } stack)
        {
            int take = Math.Min(weapon.AmmoCapacity - weapon.Rounds, stack.Rounds);
            stack.Rounds -= take;
            weapon = weapon with { Rounds = weapon.Rounds + take, AmmoPid = stack.Data.Pid, Ammo = stack.Data };
            taken.Add((stack, take));
        }
        return weapon;
    }
}

/// <summary>A drug stack a critter carries: its PRO and the units left in the fight.</summary>
public sealed class CombatDrug
{
    public string ItemKey { get; }
    public DrugPrototypeData Data { get; }
    public int Pid => Data.Pid;
    public int Quantity { get; internal set; }
    /// <summary>Units taken in this fight (they leave the critter's inventory when the fight is applied).</summary>
    public int Taken { get; internal set; }
    public CombatDrug(string itemKey, DrugPrototypeData data, int quantity)
    {
        if (string.IsNullOrWhiteSpace(itemKey)) throw new ArgumentException("Drug key is required.", nameof(itemKey));
        if (quantity < 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        ItemKey = itemKey; Data = data ?? throw new ArgumentNullException(nameof(data)); Quantity = quantity;
    }
}

/// <summary>
/// A weapon a critter carries as the AI weighs it (_ai_search_inven_weap, _ai_best_weapon): its modes with the load it
/// starts the fight with, its price with that load (itemGetCost), ITEM_HIDDEN, and whether the critter's art has each
/// mode's animation (_ai_can_use_weapon's artExists).
/// </summary>
public sealed record CarriedWeapon(string ItemKey, CombatWeapon Primary, CombatWeapon? Secondary, int Cost)
{
    public bool Hidden { get; init; }
    /// <summary>The units of the stack (a thrown weapon leaves one at a time).</summary>
    public int Quantity { get; init; } = 1;
    public bool PrimaryAnimates { get; init; } = true;
    public bool SecondaryAnimates { get; init; } = true;
    /// <summary>The PRO's attack modes (for the art check of a critter that picks it up).</summary>
    public WeaponAttackMode PrimaryMode { get; init; }
    public WeaponAttackMode SecondaryMode { get; init; }
}
