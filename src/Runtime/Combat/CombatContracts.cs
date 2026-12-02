using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

/// <summary>CE damage-type order, shared by weapon PRO damageType and critter DT/DR stat blocks.</summary>
public enum DamageType { Normal, Laser, Fire, Plasma, Electrical, Emp, Explosion }
public enum LifeStatus { Active, Dead }
/// <summary>CE hit locations; Uncalled is the plain attack, which CE resolves on the torso row.</summary>
public enum HitLocation { Head, LeftArm, RightArm, Torso, RightLeg, LeftLeg, Eyes, Groin, Uncalled }
public enum CombatActionKind { Move, Attack, EndTurn, UseHealing, LeaveCombat, SwitchHand, OpenInventory, CloseInventory, Reload, UndoMove, Overwatch, UseRadiationDrug }
public enum CombatActionStatus
{
    Ready, CombatOver, NotActive, UnknownCombatant, InvalidTarget, AlreadyThere, Unreachable,
    NotEnoughActionPoints, OutOfRange, OtherElevation, NoItem, EnemiesAware,
    /// <summary>Both arms crippled, or one with a two-handed weapon (CE COMBAT_BAD_SHOT_*_CRIPPLED).</summary>
    ArmCrippled,
    /// <summary>The player cannot aim this blow (CE critterCanAim: Fast Shot, or explosive, fire or EMP damage).</summary>
    CannotAim,
    /// <summary>A wall or scenery stands in the line of fire (CE COMBAT_BAD_SHOT_AIM_BLOCKED, combat.msg 104).</summary>
    AimBlocked,
    /// <summary>The weapon takes ammunition and holds none (CE COMBAT_BAD_SHOT_NO_AMMO).</summary>
    NoAmmo,
    /// <summary>Reloading a weapon already full, or one that takes no ammunition.</summary>
    AlreadyLoaded,
    UndoUnavailable, OverwatchUnavailable
}

/// <summary>Watch a grid direction (0–5) with the given full cone angle in degrees.</summary>
public sealed record OverwatchArc(int Direction, int AngleDegrees);

/// <summary>What a combatant wants to do; previewed and executed through the same rules.</summary>
public sealed record CombatActionProposal(string ActorId, CombatActionKind Kind, int? TargetHex = null, string? TargetId = null,
    HitLocation Location = HitLocation.Uncalled, int[]? Path = null, int? ItemPid = null)
{
    /// <summary>KLA-001 slice 31: RadAway (48) or Rad-X (109) from the inventory, as Healing Powder (UseHealing).</summary>
    public static CombatActionProposal UseRadiationDrug(string actor, int pid) => new(actor, CombatActionKind.UseRadiationDrug, ItemPid: pid);
    public static CombatActionProposal Move(string actor, int hex) => new(actor, CombatActionKind.Move, TargetHex: hex);
    public static CombatActionProposal UndoMove(string actor) => new(actor, CombatActionKind.UndoMove);
    /// <summary>A move along given hexes (the CE pathfinder's route for a creature), each one a neighbor of the last.</summary>
    public static CombatActionProposal MoveAlong(string actor, int[] path) => new(actor, CombatActionKind.Move, TargetHex: path.Length > 0 ? path[^1] : null, Path: (int[])path.Clone());
    public static CombatActionProposal Attack(string actor, string target) => new(actor, CombatActionKind.Attack, TargetId: target);
    /// <summary>An aimed blow (CE called shot): +1 AP; aimed attacks exist only against the player, whose table has every location.</summary>
    public static CombatActionProposal Attack(string actor, string target, HitLocation location) => new(actor, CombatActionKind.Attack, TargetId: target, Location: location);
    public static CombatActionProposal EndTurn(string actor) => new(actor, CombatActionKind.EndTurn);
    /// <summary>Ends the turn while reserving AP for one single-shot reaction.</summary>
    public static CombatActionProposal Overwatch(string actor, OverwatchArc arc) => new(actor, CombatActionKind.Overwatch) { WatchArc = arc };
    public OverwatchArc? WatchArc { get; init; }
    /// <summary>Takes one carried healing dose (Healing Powder) through the inventory.</summary>
    public static CombatActionProposal UseHealing(string actor) => new(actor, CombatActionKind.UseHealing);
    /// <summary>The player's Enter (CE combatAttemptEnd): ends the fight when no enemy still perceives the player.</summary>
    public static CombatActionProposal LeaveCombat(string actor) => new(actor, CombatActionKind.LeaveCombat);
    /// <summary>The player's hand swap (FO2's item slots: left hand punches, right hand kicks); it costs no AP.</summary>
    public static CombatActionProposal SwitchHand(string actor) => new(actor, CombatActionKind.SwitchHand);
    /// <summary>CE inventoryOpen in combat: 4 AP on the player's turn; inside, wielding and using items cost nothing more.</summary>
    public static CombatActionProposal OpenInventory(string actor) => new(actor, CombatActionKind.OpenInventory);
    public static CombatActionProposal CloseInventory(string actor) => new(actor, CombatActionKind.CloseInventory);
    /// <summary>The active hand's reload (CE _intface_item_reload): 2 AP, 1 with a Fast Reload weapon, only when it loads anything.</summary>
    public static CombatActionProposal Reload(string actor) => new(actor, CombatActionKind.Reload);
}

/// <summary>
/// Every term of the hit chance. Raw includes optional cover; Chance uses 5–95 except a fully blocked shot (0).
/// TargetArmorClass includes the nominal CoverArmorClassBonus before the ammunition/AC clamp; do not subtract it twice.
/// ProneTarget is the +40 against a knocked down or out target.
/// </summary>
public sealed record ToHitBreakdown(int Skill, int SkillIndex, int DistanceModifier, int StrengthPenalty, int TargetArmorClass, int Raw, int Chance,
    int ProneTarget = 0, int LocationPenalty = 0, int BlindPenalty = 0, int OneHanderModifier = 0, int AccurateBonus = 0,
    int CoverPenalty = 0, int CoverArmorClassBonus = 0, CoverKind Cover = CoverKind.None, bool CoverBlocksShot = false);

/// <summary>Damage range of one hit after the target's threshold and resistance, using the exact resolution arithmetic.</summary>
public sealed record DamageEstimate(DamageType Type, int MinRoll, int MaxRoll, int Threshold, int Resistance, int MinDamage, int MaxDamage);

public sealed record CombatActionPreview(CombatActionStatus Status, int ActionPointCost, int ActionPointsAfter,
    int[] Path, ToHitBreakdown? ToHit, DamageEstimate? Damage)
{
    public static CombatActionPreview Refused(CombatActionStatus status, int actionPoints) =>
        new(status, 0, actionPoints, Array.Empty<int>(), null, null);
}

public abstract record CombatEvent;
public sealed record CombatStarted(string[] Order) : CombatEvent;
public sealed record TurnStarted(int Round, string CombatantId, int ActionPoints) : CombatEvent;
public sealed record CombatantMoved(string CombatantId, int From, int To, int[] Path, int ActionPointsSpent) : CombatEvent;
public sealed record CombatMoveUndone(string CombatantId, int From, int To, int ActionPointsRestored, int FreeMoveRestored) : CombatEvent;
public sealed record OverwatchArmed(string CombatantId, OverwatchArc Arc, int ActionPointsReserved) : CombatEvent;
public sealed record OverwatchTriggered(string CombatantId, string TargetId, int TargetHex) : CombatEvent;
/// <param name="Kick">The blow was a kick: the player's right hand, or another critter's punch turned into one (CE _combat_attack).</param>
/// <param name="UnderStrength">The player struck with a weapon whose minimum Strength exceeds its own (CE _combat_display, combat.msg 107).</param>
public sealed record AttackResolved(string AttackerId, string TargetId, int Chance, int Roll, bool Hit, int DamageRoll, int Damage,
    int TargetHitPoints, int ActionPointsSpent, HitLocation Location = HitLocation.Uncalled, bool UnderStrength = false, bool Kick = false) : CombatEvent;
public sealed record RadiationExposure(string AttackerId, int Dose) : CombatEvent;
public sealed record ToxicGooTriggered(string CombatantId, ToxicGooEvent Exposure) : CombatEvent;
/// <summary>The player opened the inventory in a fight (4 AP) or closed it.</summary>
public sealed record InventoryOpened(string CombatantId, int ActionPointsSpent) : CombatEvent;
public sealed record InventoryClosed(string CombatantId) : CombatEvent;
/// <summary>Inside the open inventory the player changed what its hands hold: the blows of the active and the other hand.</summary>
public sealed record WeaponsChanged(string CombatantId, string Blow, string OtherHand) : CombatEvent;
/// <summary>
/// _ai_switch_weapons: an AI critter took a weapon it carries into its right hand (_inven_wield, no AP). Null
/// <paramref name="ItemKey"/> when it let go of its weapon out of ammunition (_inven_unwield).
/// </summary>
public sealed record CritterWielded(string CombatantId, string? ItemKey, int? Pid) : CombatEvent;
/// <summary>_ai_check_drugs: an AI critter took one unit of a drug it carries (2 AP), with its HP after.</summary>
/// <summary>_ai_retrieve_object: an AI critter picked up a ground item (3 AP, _check_scenery_ap_cost) after walking beside it.</summary>
public sealed record CritterPickedUp(string CombatantId, string ItemKey, int Pid, int Hex, int ActionPointsSpent) : CombatEvent;
public sealed record CritterTookDrug(string CombatantId, string ItemKey, int Pid, int HitPoints, int ActionPointsSpent) : CombatEvent;
public enum ThrownImpactKind { Ground, CritterHit, ThickStoneWall, ThinMetalWall, SceneryObstacle }

/// <summary>
/// A thrown weapon left the attacker's hand and lies on <paramref name="LandingHex"/> (CE _action_ranged), or burst there
/// and is gone (<paramref name="Spent"/>, a grenade).
/// </summary>
public sealed record WeaponThrown(
    string AttackerId,
    string Weapon,
    int LandingHex,
    int OriginHex = 0,
    int TargetHex = 0,
    ThrownImpactKind Impact = ThrownImpactKind.Ground,
    string? ObstacleKey = null,
    int? ObstacleHex = null,
    int? WeaponPid = null,
    bool Spent = false) : CombatEvent;
/// <summary>
/// A critical failure's DAM_EXPLODE took the attacker's weapon (CE _obj_drop, then the weapon hidden): the whole held item,
/// <paramref name="ItemKey"/> when it was a carried one, is gone.
/// </summary>
public sealed record WeaponLost(string CombatantId, string Weapon, string? ItemKey) : CombatEvent;
/// <summary>A spear trap reached by a combatant's step (spatial_p_proc): noticed, dodged or hit, and where its spear lands.</summary>
public sealed record TrapTriggered(string CombatantId, int Sid, TrapEventKind Kind, int Damage, int? SpearLanding) : CombatEvent;
public sealed record ExplosionHit(string TargetId, int DamageRoll, int Damage, int HitPoints);
/// <summary>A placed explosive detonated at <paramref name="CenterHex"/> (CE _queue_do_explosion / _action_explode).</summary>
public sealed record ExplosionTriggered(int CenterHex, int Radius, ExplosionHit[] Hits) : CombatEvent;
/// <summary>
/// A grenade or rocket burst at <paramref name="CenterHex"/> (attackCompute's _compute_explosion_on_extras): the others
/// within <paramref name="Radius"/> it struck, and the attacker's own backwash (<paramref name="Backwash"/> null when it
/// stood clear) with its HP after.
/// </summary>
public sealed record WeaponExploded(string AttackerId, int? WeaponPid, DamageType DamageType, int CenterHex, int Radius, ExplosionHit[] Hits,
    ExplosionHit? Backwash) : CombatEvent;
/// <summary>A missed shot or throw flew on and struck someone else (attackCompute's accidental target).</summary>
public sealed record StrayHit(string AttackerId, string TargetId, int DamageRoll, int Damage, int TargetHitPoints) : CombatEvent;
/// <summary>A weapon that takes ammunition spent rounds on an attack (CE _combat_anim_finished): how many and how many are left.</summary>
public sealed record AmmoSpent(string CombatantId, int Rounds, int Left) : CombatEvent;
/// <summary>The active weapon was reloaded from the carried ammunition: its type, the rounds now loaded and the AP spent.</summary>
public sealed record WeaponReloaded(string CombatantId, string AmmoKey, int AmmoPid, int RoundsLoaded, int Rounds, int ActionPointsSpent) : CombatEvent;
/// <summary>
/// A burst (CE _compute_spray): the opening roll against the chance, the rounds fired, how many went to the main target and
/// hit it, and every other combatant the left, center and right lines struck (rounds that hit, damage, HP after).
/// </summary>
public sealed record BurstFired(string AttackerId, string TargetId, int Chance, int Roll, int RoundsFired, int MainRounds, int MainHits,
    BurstHit[] Others) : CombatEvent;
public sealed record BurstHit(string TargetId, int Rounds, int Damage, int HitPoints);
/// <summary>The player changed the active hand's attack mode (FO2's item button): the blow now used.</summary>
public sealed record AttackModeChanged(string CombatantId, string Blow) : CombatEvent;
/// <summary>Inside the open inventory the player put on armor (its name) or took it off (null): the armor class it now has.</summary>
public sealed record ArmorChanged(string CombatantId, string? Armor, int ArmorClass) : CombatEvent;
/// <summary>The player switched hands: the blow now used.</summary>
public sealed record HandSwitched(string CombatantId, string Blow) : CombatEvent;
/// <summary>A creature runs from the fight (CE _ai_run_away): too hurt, crippled as its packet fears, or unable to hit at all.</summary>
public sealed record CombatantFleeing(string CombatantId, string Reason) : CombatEvent;
/// <summary>CE AI_MESSAGE_TYPE_*: which of the packet's combatai.msg ranges a taunt draws from.</summary>
public enum AiMessageType { Run, Move, Attack, Miss, Hit }
/// <summary>_combatai_msg: a critter's line from combatai.msg, with its packet's palette colors (_ai_print_msg floats it
/// only while no other floating text shows).</summary>
/// <summary>A line an attacker's combat_p_proc shows in the message window after a hit (display_msg; acgecko's sneer).</summary>
public sealed record CombatRemark(string CombatantId, string Text) : CombatEvent;
public sealed record CombatantTaunted(string CombatantId, AiMessageType Type, int MessageId, string Text, int Color, int OutlineColor) : CombatEvent;
/// <summary>A creature left the fight at a round's end (CE disengaging maneuver); it stays on the map where it stands.</summary>
public sealed record CombatantDisengaged(string CombatantId, int HitPoints) : CombatEvent;
/// <summary>A healing dose taken: the rolled amount, the HP actually restored (capped at the maximum) and the HP after.</summary>
/// <summary>A dose taken in the fight; <see cref="GameTime"/> is the fight's clock then (its timed drug effects start there).</summary>
public sealed record HealingUsed(string CombatantId, int Rolled, int Healed, int HitPoints, int ActionPointsSpent, long GameTime = 0) : CombatEvent;
/// <summary>KLA-001 slice 31: a radiation drug taken in the fight; the addiction roll CE drew then (null when none was drawn).</summary>
public sealed record RadiationDrugUsed(string CombatantId, int Pid, int ActionPointsSpent, long GameTime, int? AddictionRoll) : CombatEvent;
/// <summary>A combatant entered an active fight dynamically (e.g. a nearby hostile perceived the battle).</summary>
public sealed record CombatantJoined(string CombatantId, int Hex) : CombatEvent;
/// <summary>Bloco F #16: development cheats of a fight (debug panel only).</summary>
public sealed record CombatCheats(bool PlayerInvulnerable = false, bool PlayerOneHitKill = false)
{
    public static CombatCheats None { get; } = new();
}
/// <summary>Backlog #19: the share of a round handed to the world; each wanderer's walked hexes, in order (<see cref="Paths"/>).</summary>
public sealed record WorldTimeElapsed(int Ticks, string[] Wandered, IReadOnlyDictionary<string, int[]> Paths) : CombatEvent;
/// <summary>A combatant that yields at the start of its turn (Cameron's combat_p_proc): it leaves the fight alive, awarding no XP.</summary>
public sealed record CombatantYielded(string CombatantId, int HitPoints) : CombatEvent;
public sealed record CombatantDied(string CombatantId, string KillerId, int Experience) : CombatEvent;
/// <summary>A radscorpion's hit on the player: Luck roll against LK - 1; on a failure, the dose rolled, what resistance let through and the new level.</summary>
public sealed record PoisonChecked(string AttackerId, string TargetId, int LuckRoll, int Needed, bool Poisoned, int Rolled, int Absorbed, int Level) : CombatEvent;
/// <summary>A poison event at a round's end: HP lost and the HP and level after.</summary>
public sealed record PoisonDamage(string CombatantId, int Lost, int HitPoints, int Level) : CombatEvent;
/// <summary>
/// A hit made critical (from game day 1): Roll against Needed (hit margin / 10 + Critical Chance), the effect roll with
/// Better Criticals, the torso row, the massive check (StatRoll 0 when the row has none) and the flags that took effect.
/// </summary>
public sealed record CriticalHit(string AttackerId, string TargetId, int Roll, int Needed, int EffectRoll, int Effect, int Multiplier,
    int StatRoll, bool Massive, DamageFlags Flags, int Message) : CombatEvent;
/// <summary>
/// A miss made a critical failure: Roll against Needed (miss margin / 10), the effect roll after Luck, the failure flags on
/// the attacker (None when the column is empty) and, for HitSelf, the damage taken and the HP after.
/// </summary>
public sealed record CriticalFailure(string AttackerId, int Roll, int Needed, int EffectRoll, int Effect, DamageFlags Flags,
    int SelfDamageRoll, int SelfDamage, int HitPoints) : CombatEvent;
/// <summary>A turn that does nothing: knocked out, or a lost turn (the flag then clears). All AP count as AC until the next turn.</summary>
public sealed record TurnLost(string CombatantId, DamageFlags Reason, int BonusArmorClass) : CombatEvent;
/// <summary>A knocked down combatant gets up, spending up to 3 AP (CE _combat_standup).</summary>
public sealed record StoodUp(string CombatantId, int ActionPointsSpent) : CombatEvent;
/// <summary>CE attackComputeDamage / actionKnockdown: an unarmed (punch/kick), melee or explosive blow threw the defender back 1+ hexes.</summary>
public sealed record CombatantKnockedBack(string CombatantId, int FromHex, int ToHex, int Distance, bool StaysProne) : CombatEvent;
/// <summary>The knockout event fired at a round's end: the combatant lies knocked down and, unless it is the player, rejoins at the end of the next round.</summary>
public sealed record WokeUp(string CombatantId) : CombatEvent;
public sealed record TurnEnded(string CombatantId, int UnusedActionPoints, int BonusArmorClass) : CombatEvent;
/// <summary>The player ended the fight with enemies still standing (Enter); the fight then ends without a winner.</summary>
public sealed record CombatLeft(string CombatantId, string[] Survivors) : CombatEvent;
public sealed record CombatEnded(int? WinningTeam, int ExperienceAwarded) : CombatEvent;

public sealed record CombatActionResult(CombatActionStatus Status, CombatActionPreview Preview, CombatEvent[] Events);

public sealed record CombatTurnState(int Round, string? ActiveId, string[] Order, bool Over, int? WinningTeam, int ExperienceAwarded);
