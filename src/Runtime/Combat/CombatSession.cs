using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// Turn-based fight on one elevation. Every round refills everyone's AP (CE _combat_set_move_all); outside its own turn a
/// combatant adds the AP it holds to its AC, so one that has not acted yet defends with all of them.
/// Rounds re-sort the living by initiative. Kills by the player award the victim's PRO experience.
/// The turn is ended explicitly (EndTurn), never by running out of AP, so the presentation decides the pacing.
/// </summary>
public sealed partial class CombatSession : ICombatSession
{
    /// <summary>CE inventoryOpen in combat: 4 AP without Quick Pockets (the item used inside costs nothing more).</summary>
    public const int InventoryActionPoints = 4;
    /// <summary>inventoryOpen: 4 - 2 x Quick Pockets AP.</summary>
    public static int InventoryCost(CombatantState actor) => InventoryActionPoints - 2 * actor.Stats.Perks.Rank(FalloutRemake.Runtime.Perk.QuickPockets);
    private readonly List<CombatantState> _combatants;
    private readonly List<CombatEvent> _log = new();
    private readonly ICombatRandom _random;
    private string[] _order;
    private int _index, _round = 1, _experience;
    private bool _over;
    private int? _winner;
    private readonly bool _smartEndRules;
    private readonly Action<CombatSession>? _joinPerceivingHostiles;
    private bool _hostileEngagementOccurred;
    private bool _refreshingJoiners;
    private int _worldTicksGiven;
    /// <summary>
    /// Backlog #19 (live world): the world outside the fight receives its share of each round's game time as turns pass; it
    /// returns the map critters that walked meanwhile. Without it the world waits, as zclrat and zclscorp do in the original
    /// (their timed_event_p_proc skips the walk while combat_is_initialized).
    /// </summary>
    internal Func<CombatSession, int, IReadOnlyDictionary<string, int[]>>? WorldElapsed { get; set; }
    /// <summary>
    /// The remake's own approach, outside CE: an AI creature with friends picks a free hex around its target (flanking), and a
    /// blocked shot looks for a clear hex first. Off (the default), it closes in as _ai_move_steps_closer and _ai_try_attack
    /// do in CE.
    /// </summary>
    public bool TacticalApproach { get; set; }
    /// <summary>
    /// The combatai.msg lines and the dice for CE's _combatai_msg (combat_taunts on). CE rolls them on the fight's own
    /// randomBetween; here they keep their own source, so the fight's rolls stay as they are. Null: no taunts.
    /// </summary>
    public CombatTaunts? Taunts { get; set; }
    internal CombatMovement Movement { get; }
    internal CombatLineOfFire LineOfFire { get; }
    internal Func<HexBlocker, ThrownImpactKind>? ThrownObstacleClassifier { get; set; }
    private ThrownImpactKind _strayImpact;
    private string? _strayObstacleKey;
    private int? _strayObstacleHex;
    /// <summary>
    /// The world's answer when the player throws the weapon in its active hand: it moves the unit to the ground at the landing
    /// hex and returns the blows the hands now give (the next unit of a stack stays in the hand, else the bare hand's blow).
    /// Without it the thrower falls back to its bare-handed blow.
    /// </summary>
    internal Func<CombatantState, int, bool, (CombatWeapon Active, CombatWeapon Other)?>? Thrown { get; set; }
    /// <summary>
    /// A living critter of the map standing on a hex, outside this fight (null for none): CE's blast meets every critter
    /// (_obj_blocking_at), so the world builds it here and it joins the fight as it is struck.
    /// </summary>
    internal Func<int, int, CombatantState?>? Bystander { get; set; }
    /// <summary>The dude's held weapon blew up (DAM_EXPLODE): the world takes the item away and says what the hands hold now.</summary>
    internal Func<CombatantState, (CombatWeapon Active, CombatWeapon Other)?>? WeaponLost { get; set; }
    /// <summary>
    /// The dude's sneak in this fight: watchers perceive it less (isWithinPerception), and the sneak event keeps rolling on
    /// the fight's game time (SneakNext is the next one).
    /// </summary>
    public DudeSneak PlayerSneak { get; private set; }
    internal long SneakNext { get; private set; }
    internal void BeginSneak(DudeSneak sneak, long next) { PlayerSneak = sneak; SneakNext = next; }
    internal DudeSneak SneakOf(CombatantState target) => target.IsPlayer ? PlayerSneak : default;
    // attackCompute: Silent Death doubles the dude's melee or unarmed damage on a back it sneaks up on, unless the
    // defender already has the dude as who hit it (sfall applies it to criticals too).
    private bool SilentDeath(CombatantState actor, CombatantState target) => actor.IsPlayer && actor.Weapon.AddsMeleeDamage && PlayerSneak.Active
        && actor.Stats.Perks.Has(FalloutRemake.Runtime.Perk.SilentDeath) && !SneakRules.HitFromFront(actor.Rotation, target.Rotation) && target.WhoHitMe != actor.Id;
    /// <summary>
    /// The spatial scripts of each hex a mover enters (CE scriptsExecSpatialProc after every step): whether the walk stops
    /// there, the damage the mover takes, what to log and whether it consumed a random roll. Null runs none.
    /// </summary>
    internal Func<CombatantState, int, (bool Stop, int Damage, CombatEvent[] Events, bool Rolled)>? Entered { get; set; }
    internal Func<CombatantState, CombatantState, int>? ScriptedPlayerExposure { get; set; }
    /// <summary>The attacker's combat_p_proc (fixed_param 2) after a hit: a display_msg line, or null (the world's scripts).</summary>
    internal Func<CombatantState, CombatantState, string?>? HitRemark { get; set; }
    /// <summary>KLA-001 slice 31: Rad-X taken in this fight (+50 each to the resistance the exposures use).</summary>
    public int PlayerRadiationResistanceBonus { get; private set; }
    /// <summary>GVAR_RADAWAY_ADDICT as the fight began, then as its RadAway rolls leave it; the chance those rolls use.</summary>
    internal bool PlayerRadAwayAddicted { get; set; }
    internal int PlayerRadAwayAddictionChance { get; set; }
    // CE draws the AI's choices (called shots) from the same generator as the attacks.
    internal ICombatRandom Random => _random;
    /// <summary>
    /// What the player's hands hold changed inside the open inventory: the active hand's blow and the other hand's.
    /// Only on the player's turn with the inventory open; it costs nothing more.
    /// </summary>
    public bool ChangeWeapons(CombatWeapon active, CombatWeapon other)
    {
        ArgumentNullException.ThrowIfNull(active); ArgumentNullException.ThrowIfNull(other);
        if (!InventoryOpen || Active is not { IsPlayer: true } player) return false;
        player.Weapon = active; player.AlternateWeapon = other;
        _log.Add(new WeaponsChanged(player.Id, active.Name, other.Name));
        return true;
    }

    /// <summary>
    /// The player put on or took off armor inside the open inventory: its stats (AC, DR, DT) now include the armor worn,
    /// null when none. Hit points and AP are unchanged.
    /// </summary>
    public bool ChangeArmor(DerivedCombatStats stats, string? armor)
    {
        ArgumentNullException.ThrowIfNull(stats);
        if (!InventoryOpen || Active is not { IsPlayer: true } player) return false;
        if (stats.MaxHitPoints != player.Stats.MaxHitPoints || stats.MaxActionPoints != player.Stats.MaxActionPoints)
            throw new ArgumentException("Armor changes AC, DR and DT only.", nameof(stats));
        player.Stats = stats;
        _log.Add(new ArmorChanged(player.Id, armor, stats.ArmorClass));
        return true;
    }

    // The AI's own decisions (fleeing) enter the log between the actions they cause.
    internal void Report(CombatEvent e) => _log.Add(e);

    /// <param name="gameTime">The game clock (CE ticks) when the fight opens; it gates criticals and runs 5 s per round.</param>
    public CombatSession(IEnumerable<CombatantState> combatants, HexNavigation navigation, ICombatRandom random, string? initiatorId = null,
        long gameTime = CriticalRules.GameStartTicks, CombatCoverProfile? cover = null, IReadOnlySet<string>? unawareFoes = null, Func<int, bool>? isHazard = null,
        bool smartEndRules = false, Action<CombatSession>? joinPerceivingHostiles = null)
        : this(combatants, navigation, random, initiatorId, gameTime, cover, unawareFoes, isHazard, smartEndRules, joinPerceivingHostiles, compound: null)
    { }

    internal static CombatSession StartWithExperimentalCompoundCover(WorldSession world, WorldCompoundCoverBinding binding,
        IEnumerable<CombatantState> combatants, ICombatRandom random, string initiatorId)
    {
        var (profile, navigation) = binding.CaptureForExperimentalCombat(world);
        return new(combatants, navigation, random, initiatorId, world.GameTime, cover: null, unawareFoes: null,
            isHazard: null, smartEndRules: false, joinPerceivingHostiles: null, compound: profile);
    }

    internal CombatSession(IEnumerable<CombatantState> combatants, HexNavigation navigation, ICombatRandom random, string? initiatorId,
        long gameTime, CombatCoverProfile? cover, IReadOnlySet<string>? unawareFoes, Func<int, bool>? isHazard,
        bool smartEndRules, Action<CombatSession>? joinPerceivingHostiles, CompoundCoverProfile? compound, Action<CombatantState>? onTurn = null)
    {
        ArgumentNullException.ThrowIfNull(combatants); ArgumentNullException.ThrowIfNull(navigation);
        _random = random ?? throw new ArgumentNullException(nameof(random));
        if (gameTime is < CriticalRules.GameStartTicks or >= CriticalRules.GameEndTicks) throw new ArgumentOutOfRangeException(nameof(gameTime));
        GameTime = gameTime;
        _smartEndRules = smartEndRules;
        _joinPerceivingHostiles = joinPerceivingHostiles;
        _onTurn = onTurn;
        _combatants = combatants.ToList();
        if (_combatants.Count < 2 || _combatants.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != _combatants.Count)
            throw new InvalidDataException("A fight needs at least two combatants with distinct ids.");
        if (_combatants.Any(c => c.Elevation != navigation.Elevation || !c.Alive))
            throw new InvalidDataException("Every combatant must be alive and on the navigation elevation.");
        // Only crippled limbs outlast a fight; nobody enters one knocked down, out or without its turn.
        if (_combatants.Any(c => (c.Conditions & ~DamageFlags.Crippled) != 0)) throw new InvalidDataException("A combatant enters the fight prone or without its turn.");
        if (_combatants.GroupBy(c => c.Hex).Any(g => g.Count() > 1)) throw new InvalidDataException("Two combatants share a hex.");
        if (_combatants.Select(c => c.Team).Distinct().Count() < 2) throw new InvalidDataException("A fight needs two teams.");
        if (initiatorId != null && _combatants.All(c => c.Id != initiatorId)) throw new InvalidDataException("Unknown initiator.");
        // CMP-001: party members fight on the dude's side.
        if (_combatants.Any(c => c.PartyMember && (c.IsPlayer || _combatants.FirstOrDefault(p => p.IsPlayer) is not { } dude || c.Team != dude.Team)))
            throw new InvalidDataException("A party member fights on the player's team.");
        Movement = new CombatMovement(navigation, _combatants, isHazard);
        _cover = cover != null || compound != null ? new CombatCoverPolicy(cover, navigation, compound) : null;
        LineOfFire = new CombatLineOfFire(navigation, _combatants, _cover == null ? null : _cover.BlocksShot) { Bystanders = Movement.Bystanders };
        // _combat_sequence_init sets attacker and defender against each other; every other creature that noticed the player
        // ran attack_complex in combat, which marks it engaging with the player as its danger (opAttackComplex).
        CombatantState? player = _combatants.FirstOrDefault(c => c.IsPlayer);
        if (player != null)
            foreach (CombatantState foe in _combatants.Where(c => !c.IsPlayer && c.Team != player.Team))
            {
                if (unawareFoes != null && unawareFoes.Contains(foe.Id) || foe.Passive) continue;
                foe.WhoHitMe = player.Id;
                if (foe.Id == initiatorId) player.WhoHitMe = foe.Id; else foe.Engaging = true;
            }
        _hostileEngagementOccurred = _combatants.Any(c => !c.IsPlayer && (c.WhoHitMe != null || c.Engaging));
        _order = CombatInitiative.Order(_combatants, initiatorId);
        RefillActionPoints();
        _log.Add(new CombatStarted((string[])_order.Clone()));
        BeginNextTurn(first: true);
    }

    public IReadOnlyList<CombatantState> Combatants => _combatants.AsReadOnly();
    public IReadOnlyList<CombatEvent> Log => _log.AsReadOnly();
    public CombatantState? Active => _over || (uint)_index >= (uint)_order.Length ? null : Get(_order[_index]);
    public CombatTurnState Turn => new(_round, Active?.Id, (string[])_order.Clone(), _over, _winner, _experience);
    public CombatantState Get(string id) => _combatants.FirstOrDefault(c => c.Id == id)
        ?? throw new KeyNotFoundException($"Unknown combatant {id}.");
    /// <summary>The player left the fight with enemies standing (CombatLeft); Turn.WinningTeam is then null.</summary>
    public bool Left { get; private set; }
    /// <summary>The player's inventory is open (CE inventoryOpen): paid once, until it closes or the player acts otherwise.</summary>
    public bool InventoryOpen { get; private set; }
    /// <summary>Game clock in ticks: the opening time plus 5 s for every round that ended (CE _combat_sequence).</summary>
    public long GameTime { get; private set; }

    /// <summary>
    /// Enemies of <paramref name="player"/> that still perceive it (CE _combatai_want_to_stop is false while the danger source
    /// is within perception): PE x 5 in their front cone, PE x 2 around, with no line of sight involved. The knocked out
    /// are out of the fight's list; one that woke and waits to rejoin always wants to (_combatai_want_to_join). Fleeing and
    /// disengaging creatures want to stop.
    /// </summary>
    public IEnumerable<CombatantState> AwareEnemies(CombatantState player) => _combatants.Where(c => c.InFight && c.Team != player.Team && !c.KnockedOut
        && (c.WhoHitMe != null || c.Engaging)
        && !c.Fleeing && !c.Disengaging && (c.Rejoining || CritterSight.WithinPerception(c.Hex, c.Rotation, false, c.Perception, player.Hex, inCombat: true, SneakOf(player))));

    /// <summary>
    /// CE weaponGetActionPointCost, with _combat_attack's aiming: the weapon's (or bare hands') cost, one more when aimed.
    /// A critter aims only off the torso (its plain blow names the torso); the player aims through the called-shot window,
    /// so any location it names, the torso included, costs the extra AP. Fast Shot takes 1 AP off a weapon of range above
    /// 2 for the player. Never below 1.
    /// </summary>
    public static int AttackCost(CombatantState attacker, HitLocation location)
    {
        bool aiming = attacker.IsPlayer ? location != HitLocation.Uncalled : location is not (HitLocation.Torso or HitLocation.Uncalled);
        int fastShot = attacker.IsPlayer && attacker.Stats.FastShot && Range(attacker) > 2 ? 1 : 0;
        // Bonus HtH Attacks takes 1 AP off melee and unarmed blows, Bonus Rate of Fire off firearms (not throws).
        var perks = attacker.Stats.Perks;
        int perk = !attacker.IsPlayer ? 0 : attacker.Weapon.AttackType is FalloutRemake.Import.WeaponAttackType.Melee or FalloutRemake.Import.WeaponAttackType.Unarmed
            ? (perks.Has(FalloutRemake.Runtime.Perk.BonusHtHAttacks) ? 1 : 0)
            : attacker.Weapon.AttackType == FalloutRemake.Import.WeaponAttackType.Ranged && perks.Has(FalloutRemake.Runtime.Perk.BonusRateOfFire) ? 1 : 0;
        return Math.Max(1, attacker.Weapon.ActionPoints - fastShot - perk + (aiming ? 1 : 0));
    }

    /// <summary>The player in this fight is Jinxed (CE traitIsSelected(TRAIT_JINXED) || perkHasRank(gDude, PERK_JINXED)).</summary>
    public bool Jinxed => _combatants.Any(c => c.IsPlayer && c.Stats.Jinxed);

    /// <summary>CE weaponGetRange: a thrown weapon reaches at most 3 x ST hexes (Heave Ho! is not modeled).</summary>
    public static int Range(CombatantState attacker) => attacker.Weapon.Throws
        ? Math.Min(attacker.Weapon.Range, 3 * Math.Min(attacker.Stats.Special.Strength + (attacker.IsPlayer ? 2 * attacker.Stats.Perks.Rank(FalloutRemake.Runtime.Perk.HeaveHo) : 0), 10))
        : attacker.Weapon.Range;

    /// <summary>
    /// The player picks the active hand's other attack mode (the item button; free in FO2): only on its own turn, with a
    /// blow from the same item.
    /// </summary>
    public bool ChangeMode(CombatWeapon weapon)
    {
        ArgumentNullException.ThrowIfNull(weapon);
        if (Active is not { IsPlayer: true } player || weapon.Pid == null || weapon.Pid != player.Weapon.Pid) return false;
        if (InventoryOpen) { InventoryOpen = false; _log.Add(new InventoryClosed(player.Id)); }
        // Both modes fire the same item's rounds.
        player.Weapon = weapon.UsesAmmo ? weapon with { Rounds = player.Weapon.Rounds, AmmoPid = player.Weapon.AmmoPid, Ammo = player.Weapon.Ammo } : weapon;
        _log.Add(new AttackModeChanged(player.Id, weapon.Name));
        return true;
    }

    /// <summary>
    /// CE critterCanAim: the player with Fast Shot never aims; nobody aims a burst, explosive, fire or EMP damage, nor a
    /// thrown plasma weapon.
    /// </summary>
    public static bool CanAim(CombatantState attacker) => !(attacker.IsPlayer && attacker.Stats.FastShot) && !attacker.Weapon.Burst
        && attacker.Weapon.DamageType is not (DamageType.Explosion or DamageType.Fire or DamageType.Emp)
        && !(attacker.Weapon.DamageType == DamageType.Plasma && attacker.Weapon.AttackType == FalloutRemake.Import.WeaponAttackType.Throw);

    public CombatActionPreview Preview(CombatActionProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        CombatantState? actor = _combatants.FirstOrDefault(c => c.Id == proposal.ActorId);
        if (actor == null) return CombatActionPreview.Refused(CombatActionStatus.UnknownCombatant, 0);
        int ap = actor.ActionPoints;
        if (_over) return CombatActionPreview.Refused(CombatActionStatus.CombatOver, ap);
        if (actor != Active) return CombatActionPreview.Refused(CombatActionStatus.NotActive, ap);
        switch (proposal.Kind)
        {
            case CombatActionKind.EndTurn:
                return new(CombatActionStatus.Ready, 0, ap, Array.Empty<int>(), null, null);
            case CombatActionKind.Overwatch:
                return PreviewOverwatch(actor, proposal.WatchArc);
            case CombatActionKind.UndoMove:
                return PreviewUndoMove(actor);
            case CombatActionKind.Move:
                if (proposal.TargetHex is not int hex || !HexNavigation.Valid(hex)) return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
                if (hex == actor.Hex) return CombatActionPreview.Refused(CombatActionStatus.AlreadyThere, ap);
                if (actor.Immobile) return CombatActionPreview.Refused(CombatActionStatus.Unreachable, ap);
                int[]? path = proposal.Path == null ? Movement.Path(actor, hex) : Movement.Follows(actor, proposal.Path) ? proposal.Path : null;
                if (path == null) return CombatActionPreview.Refused(CombatActionStatus.Unreachable, ap);
                // The Bonus Move perk's free hexes pay first (animation's actionPointsRequired - _combat_free_move).
                int cost = Math.Max(0, path.Length * actor.ActionPointsPerHex - actor.FreeMove);
                return new(cost > ap ? CombatActionStatus.NotEnoughActionPoints : CombatActionStatus.Ready, cost, ap - cost, path, null, null);
            case CombatActionKind.LeaveCombat:
                if (!actor.IsPlayer) return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
                return new(AwareEnemies(actor).Any() ? CombatActionStatus.EnemiesAware : CombatActionStatus.Ready, 0, ap, Array.Empty<int>(), null, null);
            case CombatActionKind.SwitchHand:
                return actor.IsPlayer && actor.AlternateWeapon != null ? new(CombatActionStatus.Ready, 0, ap, Array.Empty<int>(), null, null)
                    : CombatActionPreview.Refused(CombatActionStatus.NoItem, ap);
            case CombatActionKind.UseHealing:
                if (actor.HealingDoses <= 0) return CombatActionPreview.Refused(CombatActionStatus.NoItem, ap);
                // Taken through the inventory: opening it is the cost, already paid while it stays open.
                int healCost = InventoryOpen ? 0 : InventoryCost(actor);
                return new(healCost > ap ? CombatActionStatus.NotEnoughActionPoints : CombatActionStatus.Ready,
                    healCost, ap - healCost, Array.Empty<int>(), null, null);
            case CombatActionKind.UseRadiationDrug:
                if (!actor.IsPlayer || proposal.ItemPid switch { RadiationDrugProfile.RadAwayPid => actor.RadAwayDoses, RadiationDrugProfile.RadXPid => actor.RadXDoses, _ => 0 } <= 0)
                    return CombatActionPreview.Refused(CombatActionStatus.NoItem, ap);
                int drugCost = InventoryOpen ? 0 : InventoryCost(actor);
                return new(drugCost > ap ? CombatActionStatus.NotEnoughActionPoints : CombatActionStatus.Ready,
                    drugCost, ap - drugCost, Array.Empty<int>(), null, null);
            case CombatActionKind.OpenInventory:
                if (!actor.IsPlayer) return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
                if (InventoryOpen) return new(CombatActionStatus.Ready, 0, ap, Array.Empty<int>(), null, null);
                int inventory = InventoryCost(actor);
                return new(inventory > ap ? CombatActionStatus.NotEnoughActionPoints : CombatActionStatus.Ready, inventory, ap - inventory, Array.Empty<int>(), null, null);
            case CombatActionKind.CloseInventory:
                return InventoryOpen ? new(CombatActionStatus.Ready, 0, ap, Array.Empty<int>(), null, null) : CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
            case CombatActionKind.Reload:
                if (!actor.Weapon.UsesAmmo || actor.Weapon.Rounds >= actor.Weapon.AmmoCapacity) return CombatActionPreview.Refused(CombatActionStatus.AlreadyLoaded, ap);
                if (ReloadSource(actor) == null) return CombatActionPreview.Refused(CombatActionStatus.NoItem, ap);
                int reloadCost = ReloadCost(actor.Weapon);
                return new(reloadCost > ap ? CombatActionStatus.NotEnoughActionPoints : CombatActionStatus.Ready, reloadCost, ap - reloadCost, Array.Empty<int>(), null, null);
            case CombatActionKind.Attack:
                CombatantState? target = _combatants.FirstOrDefault(c => c.Id == proposal.TargetId);
                if (target == null || target == actor || !target.InFight) return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
                return PreviewAttack(actor, target, proposal.Location, ap);
            default:
                return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
        }
    }

    private static bool WeaponBlockedByArms(CombatantState actor)
    {
        DamageFlags arms = actor.Conditions & DamageFlags.CrippledArms;
        return actor.Weapon.IsItem && (arms == DamageFlags.CrippledArms || arms != 0 && actor.Weapon.TwoHanded);
    }

    private CombatActionPreview PreviewAttack(CombatantState actor, CombatantState target, HitLocation location, int ap)
    {
        if (target.Elevation != actor.Elevation) return CombatActionPreview.Refused(CombatActionStatus.OtherElevation, ap);
        if (location is < HitLocation.Head or > HitLocation.Uncalled) return CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, ap);
        int attackCost = AttackCost(actor, location);
        CombatActionStatus status = location != HitLocation.Uncalled && (actor.PartyMember && !actor.AutoTurns || actor.IsPlayer && !CanAim(actor)) ? CombatActionStatus.CannotAim
            : WeaponBlockedByArms(actor) ? CombatActionStatus.ArmCrippled
            : CombatResolver.Reach(actor, target) > Range(actor) ? CombatActionStatus.OutOfRange
            : attackCost > ap ? CombatActionStatus.NotEnoughActionPoints
            : actor.Weapon.UsesAmmo && actor.Weapon.Rounds <= 0 ? CombatActionStatus.NoAmmo : CombatActionStatus.Ready;
        // _combat_check_bad_shot: a shot, a throw or any blow reaching past the next hex needs a free line of fire.
        int crowd = 0;
        if ((actor.Weapon.IsRanged || Range(actor) > 1) && LineOfFire.Blocked(actor, target, out crowd) && status == CombatActionStatus.Ready)
            status = CombatActionStatus.AimBlocked;
        ToHitBreakdown hit = DetermineToHit(actor, target, location, crittersOnLine: actor.Weapon.IsRanged ? crowd : 0);
        if (hit.CoverBlocksShot && status == CombatActionStatus.Ready) status = CombatActionStatus.AimBlocked;
        return new(status, attackCost, ap - attackCost, Array.Empty<int>(), hit, DamageCalculator.Estimate(actor, target));
    }

    public CombatActionResult Execute(CombatActionProposal proposal)
    {
        CombatActionPreview preview = Preview(proposal);
        if (preview.Status != CombatActionStatus.Ready) return new(preview.Status, preview, Array.Empty<CombatEvent>());
        int start = _log.Count;
        CombatantState actor = Active!;
        if (actor.PlayerControlled && (proposal.Kind is CombatActionKind.Attack or CombatActionKind.UseHealing or CombatActionKind.UseRadiationDrug or CombatActionKind.Reload
            || proposal.Kind == CombatActionKind.OpenInventory && !InventoryOpen)) InvalidateMovementUndo();
        // Any other action shuts the open inventory first (CE's inventory is modal).
        if (InventoryOpen && proposal.Kind is not (CombatActionKind.OpenInventory or CombatActionKind.CloseInventory or CombatActionKind.UseHealing
            or CombatActionKind.UseRadiationDrug))
        { InventoryOpen = false; _log.Add(new InventoryClosed(actor.Id)); }
        switch (proposal.Kind)
        {
            case CombatActionKind.OpenInventory:
                if (!InventoryOpen) { actor.ActionPoints -= preview.ActionPointCost; InventoryOpen = true; _log.Add(new InventoryOpened(actor.Id, preview.ActionPointCost)); }
                break;
            case CombatActionKind.CloseInventory:
                InventoryOpen = false; _log.Add(new InventoryClosed(actor.Id));
                break;
            case CombatActionKind.EndTurn:
                EndTurn(actor); break;
            case CombatActionKind.Overwatch:
                ArmOverwatch(actor, proposal.WatchArc!, preview);
                EndTurn(actor); break;
            case CombatActionKind.UndoMove:
                UndoMove(actor); break;
            case CombatActionKind.LeaveCombat:
                string[] survivors = _combatants.Where(c => c.InFight && c.Team != actor.Team).Select(c => c.Id).ToArray();
                _log.Add(new CombatLeft(actor.Id, survivors));
                _over = true; _winner = null; Left = true;
                EndConditions();
                _log.Add(new CombatEnded(null, _experience));
                break;
            case CombatActionKind.Move:
                Walk(actor, preview.Path);
                break;
            case CombatActionKind.SwitchHand:
                (actor.Weapon, actor.AlternateWeapon) = (actor.AlternateWeapon!, actor.Weapon);
                actor.RightHandActive = !actor.RightHandActive;
                _log.Add(new HandSwitched(actor.Id, actor.Weapon.Name));
                break;
            case CombatActionKind.UseRadiationDrug:
            {
                actor.ActionPoints -= preview.ActionPointCost;
                int? roll = null;
                if (proposal.ItemPid == RadiationDrugProfile.RadXPid) { actor.RadXDoses--; PlayerRadiationResistanceBonus += RadiationDrugProfile.RadX.Immediate; }
                else
                {
                    actor.RadAwayDoses--;
                    // item_d_take_drug's addiction roll happens as the drug is taken (the world applies it when the fight settles).
                    if (!PlayerRadAwayAddicted)
                    {
                        roll = _random.Between(1, 100);
                        PlayerRadAwayAddicted = roll <= PlayerRadAwayAddictionChance;
                    }
                }
                _log.Add(new RadiationDrugUsed(actor.Id, proposal.ItemPid!.Value, preview.ActionPointCost, GameTime, roll));
                break;
            }
            case CombatActionKind.UseHealing:
                actor.ActionPoints -= preview.ActionPointCost; actor.HealingDoses--;
                // CE critterAdjustHitPoints clamps at the maximum: the excess of the roll is lost.
                int rolled = HealingDrugProfile.RollHealing(_random), healed = Math.Min(rolled, actor.Stats.MaxHitPoints - actor.HitPoints);
                actor.HitPoints += healed;
                _log.Add(new HealingUsed(actor.Id, rolled, healed, actor.HitPoints, preview.ActionPointCost, GameTime));
                // _perform_drug_effect: the PE penalty acts at once (critterSetBonusStat updates derived stats); its +1 is queued.
                if (actor.IsPlayer)
                {
                    ChangePlayerSpecial(actor, HealingDrugProfile.PenaltyStat, HealingDrugProfile.PenaltyAmount);
                    _playerDrugEvents.Add(new SavedDrugEvent(HealingDrugProfile.Pid, HealingDrugProfile.PenaltyStat, HealingDrugProfile.RestoreAmount,
                        GameTime + (long)HealingDrugProfile.RestoreMinutes * 600));
                }
                break;
            case CombatActionKind.Attack:
                actor.ActionPoints -= preview.ActionPointCost;
                ResolveAttack(actor, Get(proposal.TargetId!), preview, proposal.Location);
                break;
            case CombatActionKind.Reload:
                Reload(actor, preview.ActionPointCost);
                break;
        }
        return new(CombatActionStatus.Ready, preview, _log.Skip(start).ToArray());
    }

    private void ResolveAttack(CombatantState actor, CombatantState target, CombatActionPreview preview, HitLocation location)
    {
        // _ai_attack and the dude's attack both turn toward the target first (animationRegisterRotateToTile).
        actor.Rotation = OriginalStraightPath.RotationTo(actor.Hex, target.Hex);
        // CE _combat_attack: anyone but the dude throwing a bare-handed punch rolls 1d4, and on a 1 kicks instead when its art
        // has ANIM_KICK_LEG. The plain kick (unarmedInitVanilla) has the punch's damage and AP, so only the blow changes.
        CombatWeapon? punch = null;
        if (!actor.IsPlayer && actor.CanKick is bool kicks && actor.Weapon is { IsItem: false, AttackType: FalloutRemake.Import.WeaponAttackType.Unarmed, Kick: false } && _random.Between(1, 4) == 1 && kicks)
            (punch, actor.Weapon) = (actor.Weapon, actor.Weapon with { Kick = true });
        CombatWeapon used = actor.Weapon;
        int fired = used.Burst ? Burst(actor, target, preview, out DamageFlags failed) : Single(actor, target, preview, location, out failed);
        SpendAmmo(actor, used, fired, failed);
        if (punch != null && actor.Weapon == used) actor.Weapon = punch;
    }

    /// <summary>
    /// CE _combatai_msg: never the dude, the dead or the knocked out; d100 above the packet's chance says nothing; an empty
    /// range says nothing; otherwise one line drawn in the range, skipped when combatai.msg lacks it. A hit uses the struck
    /// location's range (attackCompute turns an uncalled blow into the torso).
    /// </summary>
    internal void Taunt(CombatantState critter, AiMessageType type, HitLocation location = HitLocation.Torso)
    {
        if (Taunts is not { } taunts || critter.IsPlayer || !critter.Alive || critter.KnockedOut || critter.Ai is not { } ai) return;
        if (taunts.Random.Between(1, 100) > ai.Chance) return;
        if (location == HitLocation.Uncalled) location = HitLocation.Torso;
        FalloutRemake.Import.AiMessageRange range = type switch
        {
            AiMessageType.Run => ai.Run,
            AiMessageType.Move => ai.Move,
            AiMessageType.Attack => ai.Attack,
            AiMessageType.Miss => ai.Miss,
            _ => ai.Hit[(int)location]
        };
        if (range.End < range.Start) return;
        int id = taunts.Random.Between(range.Start, range.End);
        if (taunts.Message(id) is not { Length: > 0 } text) return;
        _log.Add(new CombatantTaunted(critter.Id, type, id, text, ai.Color, ai.OutlineColor));
    }

    // _action_melee: the attacker taunts the hit (a living defender) or the miss; _action_ranged: the defender does.
    private void TauntOutcome(CombatantState actor, CombatantState target, bool hit, HitLocation location)
    {
        CombatantState speaker = actor.Weapon.IsRanged ? target : actor;
        if (!hit) Taunt(speaker, AiMessageType.Miss);
        else if (target.Alive) Taunt(speaker, AiMessageType.Hit, location);
    }

    // One shot or blow (attackCompute's randomRoll path); returns the rounds it fires and the critical failure's flags.
    private int Single(CombatantState actor, CombatantState target, CombatActionPreview preview, HitLocation location, out DamageFlags failed)
    {
        _strayImpact = ThrownImpactKind.Ground;
        _strayObstacleKey = null;
        _strayObstacleHex = null;
        int? thrownPid = actor.Weapon.Pid;
        // An explosive's defender may die before its blast is worked out: the end of the fight waits for the blast.
        bool holding = actor.Weapon.Explodes;
        if (holding) HoldEnd();
        // attackCompute takes the defender's tile and the distance before anything moves (a blast centers on the tile struck).
        int targetHex = target.Hex, distance = FalloutGrid.Distance(actor.Hex, targetHex);
        int chance = preview.ToHit!.Chance, roll = _random.Between(1, 100), margin = chance - roll;
        bool hit = CombatResolver.Hits(chance, roll), critical = false, failure = false;
        // randomTranslateRoll: from game day 1 a second d100 may upgrade the hit (margin / 10 + Critical Chance - the
        // torso's 0 penalty) or the miss (miss margin / 10). The margin is taken from the clamped chance that decided the hit.
        int criticalRoll = 0, needed = 0;
        if (CriticalRules.CriticalsAllowed(GameTime))
        {
            criticalRoll = _random.Between(1, 100);
            needed = hit ? margin / 10 + actor.Stats.CriticalChance - CriticalRules.Penalty(location) : -margin / 10;
            (critical, failure) = (hit && criticalRoll <= needed, !hit && criticalRoll <= needed);
        }
        // attackCompute: with the dude Jinxed (trait or perk), a plain miss by anyone turns into a critical failure on a coin
        // flip, on any day (the dude's own failure then still waits for day 6, as attackComputeCriticalFailure does).
        if (!hit && !failure && Jinxed && _random.Between(0, 1) == 1) (failure, criticalRoll, needed) = (true, 0, 0);
        // attackCompute: Slayer makes every melee or unarmed hit of the dude critical; Sniper a firearm hit on d10 <= LK.
        if (hit && !critical && actor.IsPlayer && actor.Weapon.AddsMeleeDamage && actor.Stats.Perks.Has(FalloutRemake.Runtime.Perk.Slayer))
            (critical, criticalRoll, needed) = (true, 1, 100);
        if (hit && !critical && actor.IsPlayer && actor.Weapon.AttackType == FalloutRemake.Import.WeaponAttackType.Ranged
            && actor.Stats.Perks.Has(FalloutRemake.Runtime.Perk.Sniper) && _random.Between(1, 10) <= actor.Stats.Special.Luck)
            (critical, criticalRoll, needed) = (true, 1, 100);
        // attackCompute: a plain hit by the player's advanced unarmed blow turns critical on d100 <= its bonus, any day.
        if (hit && !critical && actor.IsPlayer && actor.Weapon.AddsMeleeDamage && actor.Weapon.BonusCriticalChance != 0
            && _random.Between(1, 100) is int bonusRoll && bonusRoll <= actor.Weapon.BonusCriticalChance)
            (critical, criticalRoll, needed) = (true, bonusRoll, actor.Weapon.BonusCriticalChance);
        int damageRoll = 0, damage = 0;
        // CE _combat_display warns the player first (combat.msg 107) when its weapon wants more Strength.
        bool weak = actor.IsPlayer && actor.Weapon.IsItem && CombatResolver.StrengthShortfall(actor) > 0;
        if (hit)
        {
            var (multiplier, flags) = critical ? CriticalStrike(actor, target, criticalRoll, needed, location) : (DamageCalculator.NormalHitMultiplier, DamageFlags.None);
            if (SilentDeath(actor, target)) multiplier *= 2;
            bool bypass = (flags & DamageFlags.Bypass) != 0;
            int threshold = bypass ? DamageCalculator.Threshold(target, actor.Weapon, true) : preview.Damage!.Threshold;
            int resistance = bypass ? DamageCalculator.Resistance(target, actor.Weapon, true) : preview.Damage!.Resistance;
            damageRoll = _random.Between(preview.Damage!.MinRoll, preview.Damage.MaxRoll);
            damage = DamageCalculator.Apply(damageRoll, actor.Weapon, threshold, resistance, multiplier, DamageCalculator.RollBonus(actor), DamageCalculator.AfterBonus(actor, target));
            damage = CheatDamage(actor, target, damage);
            target.HitPoints = Math.Max(0, target.HitPoints - damage);
            // DAM_DEAD from the table kills whatever HP are left (_damage_object then critterKill).
            if ((flags & DamageFlags.Dead) != 0) target.HitPoints = 0;
            Taunt(actor, AiMessageType.Attack);
            _log.Add(new AttackResolved(actor.Id, target.Id, chance, roll, hit, damageRoll, damage, target.HitPoints, preview.ActionPointCost, location, weak, actor.Weapon.Kick));
            if (target.Alive && flags != DamageFlags.None) ApplyResults(target, flags);
            if (target.Alive && damage > 0) ApplyKnockback(actor, target, damage);
        }
        else
        {
            Taunt(actor, AiMessageType.Attack);
            _log.Add(new AttackResolved(actor.Id, target.Id, chance, roll, hit, 0, 0, target.HitPoints, preview.ActionPointCost, location, weak, actor.Weapon.Kick));
        }
        TauntOutcome(actor, target, hit, location);
        AfterAttack(actor, target, damage);
        // CE runs the attacker's combat_p_proc (fixed_param 2) after every hit on a critter that stood before it.
        if (hit && actor.PoisonsOnHit && target.IsPlayer) Sting(actor, target);
        if (hit && target.IsPlayer && ScriptedPlayerExposure?.Invoke(actor, target) is int dose and > 0)
            _log.Add(new RadiationExposure(actor.Id, dose));
        if (hit && HitRemark?.Invoke(actor, target) is { Length: > 0 } remark) _log.Add(new CombatRemark(actor.Id, remark));
        if (!target.Alive)
        {
            int experience = actor.IsPlayer && !target.PartyMember ? target.Experience : 0;
            _experience += experience;
            _log.Add(new CombatantDied(target.Id, actor.Id, experience));
            CheckOver();
        }
        // attackCompute: a missed shot flies on past the defender; a missed grenade lands near it (both may strike another).
        CombatantState? struck = hit ? target : null;
        if (actor.Weapon.IsRanged && !hit && !failure)
            struck = StrayShot(actor, target, location, actor.Weapon.Grenade ? GrenadeLanding(targetHex, distance) : null);
        // A blast follows a hit or a plain miss (a critical failure sets DAM_CRITICAL, and nothing flies): on the defender's
        // tile, else where the miss ended.
        int? blast = actor.Weapon.Explodes && !failure ? hit ? targetHex : _landing : null;
        if (blast is int center) Explode(actor, center, struck);
        if (holding) ReleaseEnd();
        // _action_ranged: unless the throw failed critically, the weapon flies to the struck defender or the miss's
        // landing hex and stays there; a grenade is spent in its blast (hideProjectile).
        if (actor.Weapon.Throws && !failure) Throw(actor, target, hit, thrownPid, blast);
        failed = failure ? CriticalMiss(actor, criticalRoll, needed) : DamageFlags.None;
        // Killed by its own backwash: its turn ends here, as after a fatal critical failure.
        if (blast != null && !actor.Alive && !_over && Active == actor) EndTurn(actor);
        return 1;
    }

    /// <summary>
    /// attackCompute for a missed grenade: 1 to distance / 2 hexes (at least 1; CE's randomBetween(1, 0) still rolls and
    /// returns 1) from the defender, in a random direction.
    /// </summary>
    private int GrenadeLanding(int targetHex, int distance)
    {
        int throwDistance;
        if (distance / 2 >= 1) throwDistance = _random.Between(1, distance / 2);
        else { _random.Between(0, 1); throwDistance = 1; }
        int rotation = _random.Between(0, 5);
        return OriginalPathfinder.TileInDirection(targetHex, rotation, throwDistance);
    }

    /// <summary>CE explosionGetMaxTargets without sfall: the others one blast can strike.</summary>
    public const int MaxBlastTargets = 6;

    /// <summary>
    /// The hexes _compute_explosion_on_extras visits, ring by ring out to <paramref name="radius"/>: each ring starts one hex
    /// north-east of the last ring's start and walks clockwise (south-east first), turning every <c>ring</c> steps. The
    /// center is not visited; the walk stops at the map's edge.
    /// </summary>
    internal static IEnumerable<int> BlastTiles(int center, int radius)
    {
        int ringFirst = center;
        for (int ring = 1; ring <= radius; ring++)
        {
            if (FalloutGrid.Neighbor(ringFirst, 0) is not int first) yield break;
            ringFirst = first;
            int tile = first, rotation = 2;
            yield return tile;
            for (int index = 1; ; index++)
            {
                if (FalloutGrid.Neighbor(tile, rotation) is not int next) yield break;
                if (next == ringFirst) break;
                tile = next;
                if (index % ring == 0) rotation = (rotation + 1) % 6;
                yield return tile;
            }
        }
    }

    /// <summary>
    /// CE _compute_explosion_on_extras after an attack: over <see cref="BlastTiles"/>, up to <see cref="MaxBlastTargets"/>
    /// living critters other than the one struck, each with no scenery between it and the center (critters do not shield),
    /// take the weapon's damage x2 at the torso (attackComputeDamage(1, 2)) and explosion knockback away from the attacker;
    /// a critter outside the fight joins it as it is struck (<see cref="Bystander"/>).
    /// The attacker within reach takes it on its own DT and DR (DAM_BACKWASH), outside the count and without knockback.
    /// The knockbacks are applied once the rings are read (CE moves nobody before the display).
    /// </summary>
    private void Explode(CombatantState actor, int center, CombatantState? struck, int? reach = null)
    {
        HoldEnd();
        try { Blast(actor, center, struck, reach); }
        finally { ReleaseEnd(); }
    }

    private void Blast(CombatantState actor, int center, CombatantState? struck, int? reach)
    {
        int radius = reach ?? actor.Weapon.BlastRadius;
        var hits = new List<(CombatantState Critter, int Roll, int Damage)>();
        (int Roll, int Damage)? backwash = null;
        foreach (int tile in BlastTiles(center, radius))
        {
            if (hits.Count >= MaxBlastTargets) break;
            CombatantState? critter = _combatants.FirstOrDefault(c => c.Alive && c.Hex == tile && c.Elevation == actor.Elevation && c != struck);
            // Out of the fight: CE's combat list holds the whole map, so the blast strikes it and it takes part from now on.
            if (critter == null && !_combatants.Any(c => c.Hex == tile && c.Elevation == actor.Elevation && c.Alive)
                && Bystander?.Invoke(tile, actor.Elevation) is { } outsider && outsider.Alive && !LineOfFire.SceneryBetween(outsider, center)
                && TryJoinCombatant(outsider)) critter = outsider;
            if (critter == null || LineOfFire.SceneryBetween(critter, center)) continue;
            int damage = RoundsDamage(actor, critter, 1, DamageCalculator.NormalHitMultiplier, false, out int damageRoll);
            if (critter == actor) backwash = (damageRoll, damage);
            else if (!hits.Any(h => h.Critter == critter)) hits.Add((critter, damageRoll, CheatDamage(actor, critter, damage)));
        }
        foreach (var (critter, _, damage) in hits) critter.HitPoints = Math.Max(0, critter.HitPoints - damage);
        if (backwash is { } own) actor.HitPoints = Math.Max(0, actor.HitPoints - own.Damage);
        _log.Add(new WeaponExploded(actor.Id, actor.Weapon.Pid, actor.Weapon.DamageType, center, radius,
            hits.Select(h => new ExplosionHit(h.Critter.Id, h.Roll, h.Damage, h.Critter.HitPoints)).ToArray(),
            backwash is { } self ? new ExplosionHit(actor.Id, self.Roll, self.Damage, actor.HitPoints) : null));
        foreach (var (critter, _, damage) in hits)
        {
            if (critter.Alive && damage > 0) ApplyKnockback(actor, critter, damage);
            AfterAttack(actor, critter, damage);
            Killed(actor, critter);
        }
        if (backwash != null && !actor.Alive && !_log.OfType<CombatantDied>().Any(d => d.CombatantId == actor.Id))
        {
            _log.Add(new CombatantDied(actor.Id, actor.Id, 0));
            CheckOver();
        }
    }

    /// <summary>
    /// CE _compute_spray for ANIM_FIRE_BURST: the burst fires min(burst rounds, rounds loaded). One roll against the chance
    /// (Critical Chance for its critical die) opens it; a critical failure ends it there, a critical success adds 20 to the
    /// accuracy. A third of the rounds (at least one) go down the center, a third to the left and the rest to the right;
    /// half the center's (at least one, taken from the center) roll each at the main target. The center's other rounds, less
    /// those hits, then fly along the line past the target (_shoot_along_path), and the left and right ones along lines
    /// beside it: every critter met in turn takes rounds while d100 rolls at or under its own chance, the rest fly on, and
    /// at most six others are struck. A burst that hits nothing is a miss (one stray round); a missed opening roll that hit
    /// anything becomes a hit. Hits on the main target take its damage together, criticals included.
    /// </summary>
    private int Burst(CombatantState actor, CombatantState target, CombatActionPreview preview, out DamageFlags failed)
    {
        var (roll, criticalRoll, needed, hit, critical, failure, fired, mainRounds, mainHits, others) = Spray(actor, target, preview.ToHit!.Chance);
        if (!hit && !failure && Jinxed && _random.Between(0, 1) == 1) (failure, criticalRoll, needed) = (true, 0, 0);
        if (hit && !critical && actor.IsPlayer && actor.Stats.Perks.Has(FalloutRemake.Runtime.Perk.Sniper) && _random.Between(1, 10) <= actor.Stats.Special.Luck)
            (critical, criticalRoll, needed) = (true, 1, 100);
        Taunt(actor, AiMessageType.Attack);
        _log.Add(new BurstFired(actor.Id, target.Id, preview.ToHit.Chance, roll, fired, mainRounds, mainHits,
            others.Select(o => new BurstHit(o.Critter.Id, o.Rounds, o.Damage, Math.Max(0, o.Critter.HitPoints - o.Damage))).ToArray()));
        bool weak = actor.IsPlayer && CombatResolver.StrengthShortfall(actor) > 0;
        int damage = 0;
        if (hit)
        {
            var (multiplier, flags) = critical ? CriticalStrike(actor, target, criticalRoll, needed, HitLocation.Torso) : (DamageCalculator.NormalHitMultiplier, DamageFlags.None);
            damage = CheatDamage(actor, target, RoundsDamage(actor, target, mainHits, multiplier, (flags & DamageFlags.Bypass) != 0));
            target.HitPoints = Math.Max(0, target.HitPoints - damage);
            if ((flags & DamageFlags.Dead) != 0) target.HitPoints = 0;
            _log.Add(new AttackResolved(actor.Id, target.Id, preview.ToHit.Chance, roll, true, 0, damage, target.HitPoints, preview.ActionPointCost, HitLocation.Uncalled, weak));
            if (target.Alive && flags != DamageFlags.None) ApplyResults(target, flags);
        }
        else _log.Add(new AttackResolved(actor.Id, target.Id, preview.ToHit.Chance, roll, false, 0, 0, target.HitPoints, preview.ActionPointCost, HitLocation.Uncalled, weak));
        TauntOutcome(actor, target, hit, HitLocation.Torso);
        AfterAttack(actor, target, damage);
        Killed(actor, target);
        // The others take their damage with the main target's (_combat_display applies them all).
        foreach (var (critter, _, dealt) in others)
        {
            critter.HitPoints = Math.Max(0, critter.HitPoints - dealt);
            AfterAttack(actor, critter, dealt);
            Killed(actor, critter);
        }
        if (!hit && !failure) StrayShot(actor, target, HitLocation.Uncalled);
        failed = failure ? CriticalMiss(actor, criticalRoll, needed, fired) : DamageFlags.None;
        return fired;
    }


    /// <summary>
    /// _compute_spray itself: the opening roll, the rounds down the three lines and whom they struck (the others' damage is
    /// rolled, not applied), and the roll it ends on. The AI's safety check runs it too and drops the result
    /// (_combat_safety_invalidate_weapon), drawing from the same generator as CE does.
    /// </summary>
    private (int Roll, int CriticalRoll, int Needed, bool Hit, bool Critical, bool Failure, int Fired, int MainRounds, int MainHits,
        List<(CombatantState Critter, int Rounds, int Damage)> Others) Spray(CombatantState actor, CombatantState target, int accuracy)
    {
        CombatWeapon weapon = actor.Weapon;
        int range = Range(actor), fired = Math.Min(weapon.BurstRounds, weapon.Rounds);
        int roll = _random.Between(1, 100), margin = accuracy - roll, criticalRoll = 0, needed = 0;
        bool hit = margin >= 0, critical = false, failure = false;
        if (CriticalRules.CriticalsAllowed(GameTime))
        {
            criticalRoll = _random.Between(1, 100);
            needed = hit ? margin / 10 + actor.Stats.CriticalChance : -margin / 10;
            (critical, failure) = (hit && criticalRoll <= needed, !hit && criticalRoll <= needed);
        }
        var others = new List<(CombatantState Critter, int Rounds, int Damage)>();
        int mainRounds = 0, mainHits = 0;
        if (!failure)
        {
            if (critical) accuracy += 20;
            int center = Math.Max(1, fired / 3), left = fired / 3, right = fired - center - left;
            mainRounds = center / 2;
            if (mainRounds == 0) { mainRounds = 1; center--; }
            for (int i = 0; i < mainRounds; i++) if (RollSucceeds(accuracy)) mainHits++;
            mainHits += ShootAlong(actor, target, OriginalStraightPath.TileBeyond(actor.Hex, target.Hex, range), center - mainHits, others);
            int centerTile = CombatResolver.Reach(actor, target) <= 3 ? OriginalStraightPath.TileBeyond(actor.Hex, target.Hex, 3) : target.Hex;
            int rotation = OriginalStraightPath.RotationTo(centerTile, actor.Hex);
            if (FalloutGrid.Neighbor(centerTile, (rotation + 1) % 6) is int leftTile)
                mainHits += ShootAlong(actor, target, OriginalStraightPath.TileBeyond(actor.Hex, leftTile, range), left, others);
            if (FalloutGrid.Neighbor(centerTile, (rotation + 5) % 6) is int rightTile)
                mainHits += ShootAlong(actor, target, OriginalStraightPath.TileBeyond(actor.Hex, rightTile, range), right, others);
            if (!hit && (mainHits > 0 || others.Count > 0)) hit = true;
            else if (hit && mainHits == 0 && others.Count == 0) (hit, critical) = (false, false);
        }
        return (roll, criticalRoll, needed, hit, critical, failure, fired, mainRounds, mainHits, others);
    }

    /// <summary>
    /// CE _combat_safety_invalidate_weapon with no safe distance asked: an attacker within the blast is unsafe too.
    /// </summary>
    internal bool WeaponEndangersFriends(CombatantState actor, CombatantState target) => WeaponEndangersFriends(actor, target, false, out _);

    /// <summary>
    /// CE _combat_safety_invalidate_weapon. A friend is a living teammate other than the attacker and the target, not its
    /// own danger, whose DR x (the weapon's maximum - its DT) / 100 is above 0 (CE's own test). With a damage radius
    /// (<see cref="CombatWeapon.DamageRadius"/>, IN below 5 taking 5 - IN off it): unsafe with a friend nearer the target
    /// than the radius; with the attacker itself within it, safe at <paramref name="safeDistance"/> = radius - distance + 1
    /// when <paramref name="movesAway"/> (_ai_try_attack then steps back), else unsafe. A burst: a simulated spray at the
    /// torso is unsafe when it would strike a friend. Other attacks are safe.
    /// </summary>
    internal bool WeaponEndangersFriends(CombatantState actor, CombatantState target, bool movesAway, out int safeDistance) =>
        WeaponEndangersFriends(actor, target, movesAway, out safeDistance, null);

    /// <summary>
    /// The same with CE's attackerFriend (_combatTestIncidentalHit): also unsafe when <paramref name="attackerFriend"/> stands
    /// nearer the target than the radius, or among those a simulated burst strikes.
    /// </summary>
    internal bool WeaponEndangersFriends(CombatantState actor, CombatantState target, bool movesAway, out int safeDistance, CombatantState? attackerFriend)
    {
        safeDistance = 0;
        CombatWeapon weapon = actor.Weapon;
        bool Friend(CombatantState c) => c.Team == actor.Team && c != actor && c != target && c.Alive && c.WhoHitMe != c.Id
            && c.Stats.Resistance(weapon.DamageType) * (weapon.MaxDamage - c.Stats.Threshold(weapon.DamageType)) / 100 > 0;
        if (weapon.DamageRadius is int radius and > 0)
        {
            int intelligence = actor.Stats.Special.Intelligence;
            if (intelligence < 5) radius = Math.Max(0, radius - (5 - intelligence));
            if (attackerFriend != null && FalloutGrid.Distance(target.Hex, attackerFriend.Hex) < radius) return true;
            if (_combatants.Any(c => Friend(c) && FalloutGrid.Distance(target.Hex, c.Hex) < radius))
                return true;
            int own = FalloutGrid.Distance(target.Hex, actor.Hex);
            if (own > radius) return false;
            if (!movesAway) return true;
            safeDistance = radius - own + 1;
            return false;
        }
        if (!weapon.Burst || weapon.Rounds <= 0) return false;
        LineOfFire.Blocked(actor, target, out int crowd);
        var spray = Spray(actor, target, DetermineToHit(actor, target, HitLocation.Torso, crittersOnLine: crowd).Chance);
        return attackerFriend != null && spray.Others.Any(o => o.Critter == attackerFriend) || spray.Others.Any(o => Friend(o.Critter));
    }

    /// <summary>
    /// CE _cai_attackWouldIntersect: <paramref name="attacker"/>, holding a weapon, would strike <paramref name="friend"/> going
    /// for <paramref name="defender"/>: the friend is the first thing its line of fire meets, or its weapon is unsafe for the
    /// friend (_combatTestIncidentalHit: in a blast's reach or a burst's lines).
    /// </summary>
    internal bool AttackWouldIntersect(CombatantState attacker, CombatantState defender, CombatantState friend)
    {
        if (!attacker.Weapon.IsItem || Range(attacker) < 1) return false;
        if (LineOfFire.First(attacker.Hex, defender.Hex, attacker, attacker)?.Combatant == friend) return true;
        return WeaponEndangersFriends(attacker, defender, false, out _, friend);
    }

    /// <summary>The items lying on the fight's map, as the world has them now (_ai_search_environ); null for none.</summary>
    public Func<IEnumerable<CombatGroundItem>>? GroundItems { get; set; }
    private readonly List<CombatGroundItem> _thrownGround = new();
    private readonly Dictionary<string, string> _groundTaken = new(StringComparer.Ordinal);
    private readonly List<CritterItemMove> _itemMoves = new();
    /// <summary>What AI critters did with items in this fight, in order (applied with the fight).</summary>
    public IReadOnlyList<CritterItemMove> ItemMoves => _itemMoves;
    /// <summary>A ground item an AI critter picked up in this fight (the dude can no longer take it).</summary>
    public bool GroundTakenInFight(string key) => _groundTaken.ContainsKey(key);
    // The items on an elevation: the world's and the units critters threw in this fight, less those picked up.
    internal IEnumerable<CombatGroundItem> GroundAt(int elevation) => (GroundItems?.Invoke() ?? Enumerable.Empty<CombatGroundItem>())
        .Concat(_thrownGround).Where(g => g.Elevation == elevation && !_groundTaken.ContainsKey(g.Key));
    internal void RecordItemMove(CritterItemMove move) => _itemMoves.Add(move);
    internal void TakeGround(CombatGroundItem item, string critter)
    {
        _groundTaken[item.Key] = critter;
        _itemMoves.Add(new CritterItemMove(CritterItemMoveKind.PickUp, critter, item.Key, item.Quantity));
    }

    /// <summary>CE _combatNumTurns: the full rounds played before this one (0 in the first).</summary>
    public int CombatTurns => _round - 1;
    /// <summary>
    /// CE dudeIsAddicted(pid): the addiction global of the drug (gDrugDescriptions) is set. _item_d_take_drug asks it even
    /// for a critter; null counts as not addicted.
    /// </summary>
    public Func<int, bool>? PlayerAddicted { get; set; }

    internal const int StimpakPid = 40, SuperStimpakPid = 144, HealingPowderPid = 273, JetPid = 259, JetAntidotePid = 260;
    // gDrugDescriptions field_8: queued effects of the same drug that stop another dose (Buffout, Mentats, Psycho, Jet).
    static readonly Dictionary<int, int> DoseLimits = new() { [87] = 4, [53] = 4, [110] = 4, [JetPid] = 4 };
    /// <summary>CE itemIsHealing (gHealingItemPids): Stimpak, Super Stimpak, Healing Powder.</summary>
    internal static bool IsHealing(int pid) => pid is StimpakPid or SuperStimpakPid or HealingPowderPid;

    /// <summary>
    /// CE _item_d_take_drug for an AI critter: none for the dead or robots; the Jet antidote only ends a Jet addiction of
    /// the dude's (the withdrawal is not modeled); unless _drug_effect_allowed refuses (4 queued effects of Buffout,
    /// Mentats, Psycho or Jet), the immediate effect (_perform_drug_effect) and its two delayed effects queued; then, unless
    /// the dude is addicted to it, d100 against the addiction chance (the withdrawal it may start on the critter is not
    /// modeled). The delayed effects are not applied within the fight, and none of the stat changes outlast it.
    /// </summary>
    internal bool TakeDrug(CombatantState critter, CombatDrug drug)
    {
        if (!critter.Alive || critter.BodyType == 2) return false;
        if (drug.Pid == JetAntidotePid && PlayerAddicted?.Invoke(JetPid) == true) return true;
        FalloutRemake.Import.DrugPrototypeData data = drug.Data;
        if (!DoseLimits.TryGetValue(drug.Pid, out int limit) || critter.DrugEvents.GetValueOrDefault(drug.Pid) < limit)
        {
            PerformDrugEffect(critter, data.Stats, data.Immediate);
            int queued = (data.First.Any(a => a != 0) ? 1 : 0) + (data.Second.Any(a => a != 0) ? 1 : 0);
            if (queued > 0) critter.DrugEvents[drug.Pid] = critter.DrugEvents.GetValueOrDefault(drug.Pid) + queued;
        }
        if (PlayerAddicted?.Invoke(drug.Pid) != true) _random.Between(1, 100);
        return true;
    }

    // CE _perform_drug_effect: stat -2 first makes the next stat random between the first two amounts; current HP stops the
    // critter fleeing (CRITTER_MANUEVER_FLEEING).
    private void PerformDrugEffect(CombatantState critter, int[] stats, int[] amounts)
    {
        int start = 0;
        bool minimum = false;
        if (stats[0] == FalloutRemake.Import.DrugPrototypeData.RandomStat) { start = 1; minimum = true; }
        for (int i = start; i < 3; i++)
        {
            int stat = stats[i];
            if (stat == FalloutRemake.Import.DrugPrototypeData.UnusedStat) continue;
            if (stat == FalloutRemake.Import.DrugPrototypeData.CurrentHitPoints) critter.Fleeing = false;
            int amount = minimum ? _random.Between(amounts[i - 1], amounts[i]) : amounts[i];
            minimum = false;
            critter.AdjustDrugStat(stat, amount);
        }
    }

    /// <summary>aiHaveAmmo for <paramref name="weapon"/>: a carried stack with rounds that weaponCanBeReloadedWith accepts.</summary>
    internal static bool AiHasAmmo(CombatantState actor, CombatWeapon weapon) =>
        weapon.UsesAmmo && weapon.Pid != FirearmReload.SolarScorcherPid && actor.Ammunition.Any(s => AmmoFits(weapon, s));

    private static bool AmmoFits(CombatWeapon weapon, CombatAmmo stack) =>
        stack.Rounds > 0 && stack.Data.Caliber == weapon.Caliber && (weapon.Rounds == 0 || stack.Data.Pid == weapon.AmmoPid);

    /// <summary>
    /// _ai_try_attack's reload: weaponReload from the first carried stack that fits (aiHaveAmmo), from its top box only
    /// (ammoGetQuantity); an emptied top box is destroyed and the full ones under it stay. The reload's AP are spent, or all
    /// that are left when fewer (sfall's fix). False when nothing fits.
    /// </summary>
    internal bool AiReload(CombatantState actor)
    {
        CombatWeapon weapon = actor.Weapon;
        if (AiReloadFrom(weapon, actor.Ammunition) is not var (stack, take)) return false;
        int cost = ReloadCost(weapon);
        stack.Rounds -= take;
        actor.Weapon = weapon with { Rounds = weapon.Rounds + take, AmmoPid = stack.Data.Pid, Ammo = stack.Data };
        int spent = Math.Min(cost, actor.ActionPoints);
        actor.ActionPoints -= spent;
        _log.Add(new WeaponReloaded(actor.Id, stack.Key, stack.Data.Pid, take, actor.Weapon.Rounds, spent));
        return true;
    }

    /// <summary>
    /// aiHaveAmmo and weaponReload: the first stack that fits and the rounds its top box gives the weapon (up to its
    /// magazine); null when nothing fits or it takes no ammunition (the Solar Scorcher neither).
    /// </summary>
    internal static (CombatAmmo Stack, int Rounds)? AiReloadFrom(CombatWeapon weapon, IEnumerable<CombatAmmo> ammunition)
    {
        if (!weapon.UsesAmmo || weapon.Pid == FirearmReload.SolarScorcherPid || ammunition.FirstOrDefault(s => AmmoFits(weapon, s)) is not { } stack)
            return null;
        int box = Math.Max(1, stack.Data.Quantity), top = (stack.Rounds - 1) % box + 1;
        return (stack, Math.Min(weapon.AmmoCapacity - weapon.Rounds, top));
    }

    // randomRoll(difficulty, 0) >= ROLL_SUCCESS: the d100, then the critical die from day 1 (its result unused here).
    private bool RollSucceeds(int difficulty)
    {
        bool success = difficulty - _random.Between(1, 100) >= 0;
        if (CriticalRules.CriticalsAllowed(GameTime)) _random.Between(1, 100);
        return success;
    }

    /// <summary>
    /// CE _shoot_along_path: from the attacker toward <paramref name="end"/>, each critter on the line (not walls or other
    /// objects, which stop it) takes rounds while d100 rolls at or under its own chance (torso, crowd included). Rounds that
    /// strike the main target are returned; the others are added up per critter. A critter of the map outside the fight
    /// stops the line too (the project does not damage it).
    /// </summary>
    private int ShootAlong(CombatantState actor, CombatantState target, int end, int rounds, List<(CombatantState Critter, int Rounds, int Damage)> others)
    {
        int mainHits = 0, current = actor.Hex;
        object? previous = actor;
        for (int guard = 0; guard < 400; guard++)
        {
            if (rounds <= 0 || current == end || others.Count >= 6) break;
            CombatLineOfFire.Obstacle? obstacle = LineOfFire.First(current, end, actor, previous);
            if (obstacle is not { Combatant: { } critter }) break;
            LineOfFire.Blocked(actor, critter, out int crowd);
            var shot = DetermineToHit(actor, critter, HitLocation.Torso, crittersOnLine: crowd);
            if (shot.CoverBlocksShot) break;
            int accuracy = shot.Chance, hits = 0;
            // The roll comes first, so a line that ran out of rounds still throws one more d100.
            while (_random.Between(1, 100) <= accuracy && rounds > 0) { rounds--; hits++; }
            if (hits != 0)
            {
                if (critter == target) mainHits += hits;
                else
                {
                    int damage = RoundsDamage(actor, critter, hits, DamageCalculator.NormalHitMultiplier, false);
                    int index = others.FindIndex(o => o.Critter == critter);
                    if (index < 0) others.Add((critter, hits, damage));
                    else others[index] = (critter, others[index].Rounds + hits, others[index].Damage + damage);
                }
            }
            current = critter.Hex; previous = critter;
        }
        return mainHits;
    }

    // attackComputeDamage(attack, rounds, multiplier): a damage roll per round, each through DT and DR, then the dude's
    // after-bonus once.
    private int RoundsDamage(CombatantState actor, CombatantState victim, int rounds, int multiplier, bool bypass) =>
        RoundsDamage(actor, victim, rounds, multiplier, bypass, out _);

    // The same, with the last round's damage roll.
    private int RoundsDamage(CombatantState actor, CombatantState victim, int rounds, int multiplier, bool bypass, out int lastRoll)
    {
        var (min, max) = DamageCalculator.RollRange(actor, actor.Weapon);
        int threshold = DamageCalculator.Threshold(victim, actor.Weapon, bypass);
        int resistance = DamageCalculator.Resistance(victim, actor.Weapon, bypass, DamageCalculator.HasFinesse(actor));
        int total = 0, bonus = DamageCalculator.RollBonus(actor);
        lastRoll = 0;
        for (int round = 0; round < rounds; round++)
            total += DamageCalculator.Apply(lastRoll = _random.Between(min, max), actor.Weapon, threshold, resistance, multiplier, bonus);
        return total + DamageCalculator.AfterBonus(actor, victim);
    }

    // The player's SPECIAL before the 1–10 clamp and the drug events still queued (WorldCombat hands both over at the start).
    private int[]? _playerSpecialRaw;
    private readonly List<SavedDrugEvent> _playerDrugEvents = new();

    /// <summary>The player's unclamped effective SPECIAL and pending drug events, so drug changes during the fight act as in CE.</summary>
    internal void SetPlayerDrugState(int[] unclampedSpecial, IEnumerable<SavedDrugEvent> pending)
    {
        if (unclampedSpecial is not { Length: 7 }) throw new ArgumentException("SPECIAL has seven stats.", nameof(unclampedSpecial));
        _playerSpecialRaw = unclampedSpecial.ToArray();
        _playerDrugEvents.Clear(); _playerDrugEvents.AddRange(pending);
    }
    /// <summary>Drug events still queued for the player in this fight.</summary>
    public IReadOnlyList<SavedDrugEvent> PlayerDrugEvents => _playerDrugEvents.ToArray();

    // critterSetBonusStat on a SPECIAL stat: the value clamps to 1–10 and the derived stats follow (Sequence is 2 x PE).
    private void ChangePlayerSpecial(CombatantState player, int stat, int amount)
    {
        _playerSpecialRaw ??= player.Stats.Special.ToArray();
        _playerSpecialRaw[stat] += amount;
        int[] before = player.Stats.Special.ToArray(), after = before.ToArray();
        after[stat] = Math.Clamp(_playerSpecialRaw[stat], 1, 10);
        int sequence = player.Stats.Sequence + (stat == 1 ? 2 * (after[1] - before[1]) : 0);
        player.Stats = player.Stats with { Special = Special.From(after), Sequence = sequence };
    }

    /// <summary>
    /// Bloco F #16: development cheats for manual testing, off unless a debug panel turns them on (never saved). God mode
    /// keeps the player's HP (CombatantState.Invulnerable, every damage source); one-hit kill makes each hit the player lands
    /// on a foe lethal.
    /// </summary>
    public CombatCheats Cheats
    {
        get => _cheats;
        set
        {
            _cheats = value ?? CombatCheats.None;
            foreach (CombatantState c in _combatants.Where(c => c.IsPlayer)) c.Invulnerable = _cheats.PlayerInvulnerable;
        }
    }
    private CombatCheats _cheats = CombatCheats.None;
    private int CheatDamage(CombatantState actor, CombatantState target, int damage) =>
        _cheats.PlayerOneHitKill && actor.IsPlayer && target.Team != actor.Team ? Math.Max(damage, target.HitPoints) : damage;

    /// <summary>Bloco F #16 (debug): every foe of the player still standing in this fight dies now, with its XP, as if the player killed it.</summary>
    public CombatEvent[] CheatKillHostiles()
    {
        int start = _log.Count;
        if (_over || _combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is not { } player) return Array.Empty<CombatEvent>();
        // Passive combatants (villagers, unprovoked geckos) are no hostiles: the cheat leaves them standing.
        foreach (CombatantState foe in _combatants.Where(c => !c.IsPlayer && c.Alive && c.Team != player.Team && !c.Passive).ToArray())
        {
            foe.HitPoints = 0;
            Killed(player, foe);
        }
        return _log.Skip(start).ToArray();
    }

    // A combatant left without HP dies once: XP to the player for an enemy (CombatantDied), then the fight may end.
    private void Killed(CombatantState actor, CombatantState victim)
    {
        if (victim.Alive || _log.OfType<CombatantDied>().Any(d => d.CombatantId == victim.Id)) return;
        int experience = actor.IsPlayer && victim.Team != actor.Team ? victim.Experience : 0;
        _experience += experience;
        _log.Add(new CombatantDied(victim.Id, actor.Id, experience));
        CheckOver();
    }

    /// <summary>
    /// _combat_anim_finished: a weapon that takes ammunition loses the rounds the attack spent (a burst's rounds, else one;
    /// twice that for the Super Cattle Prod and the Mega Power Fist, _item_w_compute_ammo_cost). A firearm's critical
    /// failure with LoseAmmo spends all it held. CE could leave those two weapons below zero; the project stops at 0.
    /// </summary>
    private void SpendAmmo(CombatantState actor, CombatWeapon used, int fired, DamageFlags failed)
    {
        if (!used.UsesAmmo || actor.Weapon.Pid != used.Pid) return;
        bool ranged = used.AttackType == FalloutRemake.Import.WeaponAttackType.Ranged;
        int spent = ranged ? fired : 1;
        if (used.Pid is SuperCattleProdPid or MegaPowerFistPid) spent *= 2;
        if (ranged && (failed & DamageFlags.LoseAmmo) != 0) spent = actor.Weapon.Rounds;
        int left = Math.Max(0, actor.Weapon.Rounds - spent);
        actor.Weapon = actor.Weapon with { Rounds = left };
        _log.Add(new AmmoSpent(actor.Id, spent, left));
    }
    public const int SuperCattleProdPid = 399, MegaPowerFistPid = 407;

    /// <summary>CE weaponGetActionPointCost for a reload hit mode: 2, or 1 with a Fast Reload weapon.</summary>
    public static int ReloadCost(CombatWeapon weapon) => weapon.WeaponPerk == FalloutRemake.Runtime.Perk.WeaponFastReload ? 1 : 2;

    private static CombatAmmo? ReloadSource(CombatantState actor) => FirearmReload.Source(actor.Weapon, actor.Ammunition);

    // _intface_item_reload: weaponAttemptReload until the weapon is full or nothing fits; the AP are paid once it loaded.
    private void Reload(CombatantState actor, int cost)
    {
        var taken = new List<(CombatAmmo Stack, int Rounds)>();
        actor.Weapon = FirearmReload.Fill(actor.Weapon, actor.Ammunition, taken);
        int loaded = actor.Weapon.Rounds - taken.Sum(t => t.Rounds);
        foreach (var (stack, rounds) in taken)
        {
            loaded += rounds;
            _log.Add(new WeaponReloaded(actor.Id, stack.Key, stack.Data.Pid, rounds, loaded, 0));
        }
        actor.ActionPoints = Math.Max(0, actor.ActionPoints - cost);
        if (_log[^1] is WeaponReloaded last) _log[^1] = last with { ActionPointsSpent = cost };
    }

    private int _landing;

    /// <summary>
    /// attackCompute after a plain ranged miss: the shot flies on _tile_num_beyond's distance (the weapon's range) past the
    /// defender (a grenade toward <paramref name="landing"/>); the first obstacle on that stretch, else whatever blocks
    /// walkers where it lands, is struck instead (normal damage, no critical, explosion knockback). A wall only stops it.
    /// _check_ranged_miss never strikes anyone in CE (its final test is inverted), so it is not reproduced. Returns the
    /// critter struck, if any.
    /// </summary>
    private CombatantState? StrayShot(CombatantState actor, CombatantState target, HitLocation location, int? landing = null)
    {
        _landing = landing ?? OriginalStraightPath.TileBeyond(actor.Hex, target.Hex, Range(actor));
        CombatLineOfFire.Obstacle? struck = LineOfFire.Beyond(target, _landing);
        if (struck == null)
        {
            _strayImpact = ThrownImpactKind.Ground;
            _strayObstacleKey = null;
            _strayObstacleHex = null;
            return null;
        }
        _landing = struck.Hex;
        if (struck.Combatant is not { Alive: true } victim)
        {
            _strayImpact = struck.Source != null ? ClassifyThrownObstacle(struck.Source) : ThrownImpactKind.SceneryObstacle;
            _strayObstacleKey = struck.Source?.Key;
            _strayObstacleHex = struck.Hex;
            return null;
        }
        CoverResult cover = CoverAt(actor, victim);
        if (cover.Kind == CoverKind.Full)
        {
            _landing = _cover!.SourceHex(cover.Sources[0]);
            string coverKey = cover.Sources[0];
            HexBlocker? coverBlocker = Movement.Navigation.ShotBlockersAt(_landing).FirstOrDefault(b => b.Key == coverKey);
            _strayImpact = coverBlocker != null ? ClassifyThrownObstacle(coverBlocker) : ThrownImpactKind.ThickStoneWall;
            _strayObstacleKey = coverKey;
            _strayObstacleHex = _landing;
            return null;
        }
        _strayImpact = ThrownImpactKind.CritterHit;
        _strayObstacleKey = victim.Id;
        _strayObstacleHex = victim.Hex;
        DamageEstimate estimate = DamageCalculator.Estimate(actor, victim);
        int damageRoll = _random.Between(estimate.MinRoll, estimate.MaxRoll);
        int damage = DamageCalculator.Apply(damageRoll, actor.Weapon, estimate.Threshold, estimate.Resistance, DamageCalculator.NormalHitMultiplier,
            DamageCalculator.RollBonus(actor), DamageCalculator.AfterBonus(actor, victim));
        victim.HitPoints = Math.Max(0, victim.HitPoints - damage);
        _log.Add(new StrayHit(actor.Id, victim.Id, damageRoll, damage, victim.HitPoints));
        if (victim.Alive && damage > 0) ApplyKnockback(actor, victim, damage);
        AfterAttack(actor, victim, damage);
        if (!victim.Alive)
        {
            int experience = actor.IsPlayer && victim.Team != actor.Team ? victim.Experience : 0;
            _experience += experience;
            _log.Add(new CombatantDied(victim.Id, actor.Id, experience));
            CheckOver();
        }
        return victim;
    }

    private ThrownImpactKind ClassifyThrownObstacle(HexBlocker blocker)
    {
        if (ThrownObstacleClassifier != null) return ThrownObstacleClassifier(blocker);
        if (blocker.IsDoor
            || blocker.Key.Contains("door", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("arch", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("pipe", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("metal", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("grate", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("fence", StringComparison.OrdinalIgnoreCase))
            return ThrownImpactKind.ThinMetalWall;
        return blocker.FidType == 3 ? ThrownImpactKind.ThickStoneWall : ThrownImpactKind.SceneryObstacle;
    }

    private bool IsRecoverableLandingHex(CombatantState actor, int hex) =>
        HexNavigation.Valid(hex) && (Movement.PassableIgnoringCritters(hex, actor)
            || Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(hex, d) is int n && Movement.PassableIgnoringCritters(n, actor)));

    private int EnsureRecoverableLandingHex(CombatantState actor, int fromHex, int candidateLanding)
    {
        if (IsRecoverableLandingHex(actor, candidateLanding)) return candidateLanding;
        var line = new List<int>();
        OriginalStraightPath.FirstBlocked(fromHex, candidateLanding, tile => { line.Add(tile); return false; }, nodeStep: 32);
        for (int i = line.Count - 1; i >= 0; i--)
            if (IsRecoverableLandingHex(actor, line[i])) return line[i];
        return fromHex;
    }

    // The thrown weapon leaves the hand; the world places it (or spends it, when it burst at <blast>) and says what the
    // hands hold now.
    private void Throw(CombatantState actor, CombatantState target, bool hit, int? weaponPid, int? blast = null)
    {
        int landing = blast ?? EnsureRecoverableLandingHex(actor, actor.Hex, hit ? target.Hex : _landing);
        ThrownImpactKind impact = hit ? ThrownImpactKind.CritterHit : _strayImpact;
        string? obstacleKey = hit ? target.Id : _strayObstacleKey;
        int? obstacleHex = hit ? target.Hex : _strayObstacleHex;
        string weapon = actor.Weapon.Name;
        if (actor.IsPlayer && Thrown?.Invoke(actor, landing, blast != null) is var (active, other)) { actor.Weapon = active; actor.AlternateWeapon = other; }
        else if (!actor.IsPlayer && actor.HeldItemKey is string key && actor.CarriedWeapons.FirstOrDefault(w => w.ItemKey == key) is { } carried)
        {
            // CE _action_ranged: itemRemove one unit, itemReplace puts the rest of the stack back in the hand. The unit lies
            // where it landed (applied with the fight); another critter may pick it up meanwhile.
            int thrown = actor.ThrownUnits[key] = actor.ThrownUnits.GetValueOrDefault(key) + 1;
            string groundKey = $"thrown:{_itemMoves.Count}";
            if (blast != null) _itemMoves.Add(new CritterItemMove(CritterItemMoveKind.Spend, actor.Id, key, 1));
            else
            {
                _itemMoves.Add(new CritterItemMove(CritterItemMoveKind.Throw, actor.Id, key, 1, landing, actor.Elevation));
                _thrownGround.Add(new CombatGroundItem(groundKey, landing, actor.Elevation, carried.Primary.Pid ?? 0, 1)
                    { Weapon = carried with { ItemKey = groundKey, Quantity = 1 }, AnimationCode = carried.Primary.AnimationCode,
                      PrimaryMode = carried.PrimaryMode, SecondaryMode = carried.SecondaryMode });
            }
            if (thrown >= carried.Quantity)
            {
                actor.Weapon = actor.NaturalWeapon ?? CombatWeapon.Unarmed();
                actor.SecondMode = null; actor.HeldItemKey = null;
            }
        }
        else actor.Weapon = CombatWeapon.UnarmedFor(actor.Stats, 1, kick: actor.RightHandActive);
        _log.Add(new WeaponThrown(actor.Id, weapon, landing, actor.Hex, target.Hex, impact, obstacleKey, obstacleHex, weaponPid, Spent: blast != null));
    }

    /// <summary>
    /// DAM_EXPLODE's weapon loss: _obj_drop takes the whole held object out of the inventory and the explosion hides it. The
    /// dude's world takes the item (<see cref="WeaponLost"/>); a critter's carried weapon is spent with the fight
    /// (<see cref="CritterItemMoveKind.Spend"/>, every unit not thrown yet). The hand then strikes bare (or naturally).
    /// </summary>
    private void LoseWeapon(CombatantState actor)
    {
        string weapon = actor.Weapon.Name;
        string? itemKey = null;
        if (actor.IsPlayer)
        {
            if (WeaponLost?.Invoke(actor) is var (active, other)) { actor.Weapon = active; actor.AlternateWeapon = other; }
            else actor.Weapon = CombatWeapon.UnarmedFor(actor.Stats, 1, kick: actor.RightHandActive);
        }
        else
        {
            if (actor.HeldItemKey is string key && actor.CarriedWeapons.FirstOrDefault(w => w.ItemKey == key) is { } carried)
            {
                int left = carried.Quantity - actor.ThrownUnits.GetValueOrDefault(key);
                if (left > 0) _itemMoves.Add(new CritterItemMove(CritterItemMoveKind.Spend, actor.Id, key, left));
                actor.ThrownUnits[key] = carried.Quantity;
                itemKey = key;
            }
            actor.Weapon = actor.NaturalWeapon ?? CombatWeapon.Unarmed();
            actor.SecondMode = null; actor.HeldItemKey = null;
        }
        _log.Add(new WeaponLost(actor.Id, weapon, itemKey));
    }

    /// <summary>
    /// attackComputeCriticalHit on the torso row: d100 + Better Criticals picks the effect; a row with a massive check rolls
    /// d10 against the defender's stat + modifier and adds its flags on a failure (statRoll). Returns the multiplier and flags.
    /// </summary>
    private (int Multiplier, DamageFlags Flags) CriticalStrike(CombatantState attacker, CombatantState target, int roll, int needed, HitLocation location)
    {
        int effectRoll = _random.Between(1, 100) + attacker.Stats.BetterCriticals, effect = CriticalRules.Effect(effectRoll);
        CriticalEffect row = target.IsPlayer ? CriticalRules.Player(location, effect) : CriticalRules.Critter(target.KillType, location, effect);
        DamageFlags flags = row.Flags;
        int message = row.Message, statRoll = 0;
        bool massive = false;
        if (row.MassiveStat != -1)
        {
            statRoll = _random.Between(1, 10);
            if (statRoll > target.Stats.Special.ToArray()[row.MassiveStat] + row.MassiveModifier) { flags |= row.MassiveFlags; message = row.MassiveMessage; massive = true; }
        }
        if ((flags & DamageFlags.CrippleRandom) != 0) flags = flags & ~DamageFlags.CrippleRandom | CriticalRules.RandomCripple(_random.Between(0, 3));
        _log.Add(new CriticalHit(attacker.Id, target.Id, roll, needed, effectRoll, effect, row.Multiplier, statRoll, massive, flags, message));
        return (row.Multiplier, flags);
    }

    /// <summary>
    /// attackComputeCriticalFailure: the player's wait for game day 6 (a plain miss before). d100 - 5 x (LK - 5) picks the
    /// weapon's failure column. Applied: lost turn (no AP left now, the next turn lost), knockdown, random cripple and the
    /// self hit (x2, the attacker's own DT/DR, one roll per round a firearm fired). HurtSelf has no effect in CE. LoseAmmo
    /// empties a firearm (<see cref="SpendAmmo"/>). Explode: the weapon's damage x2 on the attacker's own DT/DR (one round),
    /// a blast from the attacker's hex over the others (_compute_explosion_on_extras(attack, 1): a grenade's radius, else
    /// the rocket's) and the weapon gone (<see cref="LoseWeapon"/>). Drop, RandomHit, Destroy, Dud and OnFire are reported
    /// but not applied. Returns the flags drawn.
    /// </summary>
    private DamageFlags CriticalMiss(CombatantState attacker, int roll, int needed, int rounds = 1)
    {
        if (attacker.IsPlayer && !CriticalRules.PlayerFailuresAllowed(GameTime)) return DamageFlags.None;
        int effectRoll = _random.Between(1, 100) - 5 * (attacker.Stats.Special.Luck - 5), effect = CriticalRules.FailureEffect(effectRoll);
        DamageFlags flags = CriticalRules.Failure(attacker.Weapon.CriticalFailureType, effect);
        int selfRoll = 0, selfDamage = 0;
        if ((flags & DamageFlags.HitSelf) != 0)
        {
            var (min, max) = DamageCalculator.RollRange(attacker, attacker.Weapon);
            int threshold = DamageCalculator.Threshold(attacker, attacker.Weapon), resistance = DamageCalculator.Resistance(attacker, attacker.Weapon, finesse: DamageCalculator.HasFinesse(attacker));
            for (int round = 0; round < (attacker.Weapon.AttackType == FalloutRemake.Import.WeaponAttackType.Ranged ? rounds : 1); round++)
            {
                selfRoll = _random.Between(min, max);
                selfDamage += DamageCalculator.Apply(selfRoll, attacker.Weapon, threshold, resistance);
            }
            attacker.HitPoints = Math.Max(0, attacker.HitPoints - selfDamage);
        }
        if ((flags & DamageFlags.Explode) != 0)
        {
            // attackComputeCriticalFailure: attackComputeDamage(attack, 1, 2) with DAM_HIT cleared strikes the attacker.
            selfDamage = RoundsDamage(attacker, attacker, 1, DamageCalculator.NormalHitMultiplier, false, out selfRoll);
            attacker.HitPoints = Math.Max(0, attacker.HitPoints - selfDamage);
        }
        if ((flags & DamageFlags.LoseTurn) != 0) attacker.ActionPoints = 0;
        if ((flags & DamageFlags.CrippleRandom) != 0) flags = flags & ~DamageFlags.CrippleRandom | CriticalRules.RandomCripple(_random.Between(0, 3));
        _log.Add(new CriticalFailure(attacker.Id, roll, needed, effectRoll, effect, flags, selfRoll, selfDamage, attacker.HitPoints));
        if ((flags & DamageFlags.Explode) != 0)
        {
            // attackCompute ends with the blast from the attacker (DAM_CRITICAL set, so not the defender's), then
            // _action_ranged/_action_melee drops the weapon and hides it.
            Explode(attacker, attacker.Hex, attacker, attacker.Weapon.Grenade ? CombatWeapon.GrenadeRadius : CombatWeapon.RocketRadius);
            LoseWeapon(attacker);
        }
        if (!attacker.Alive)
        {
            // Killed by its own blow: no XP, and its turn ends here.
            _log.Add(new CombatantDied(attacker.Id, attacker.Id, 0));
            CheckOver();
            if (!_over && Active == attacker) EndTurn(attacker);
            return flags;
        }
        ApplyResults(attacker, flags);
        // _combat_attack: an attacker its own failure knocked down gets up at once, unless the turn is lost.
        if (Active == attacker && (attacker.Conditions & DamageFlags.KnockedDown) != 0
            && (attacker.Conditions & DamageFlags.LoseTurn) == 0) StandUp(attacker);
        return flags;
    }

    /// <summary>
    /// _combat_attack and _apply_damage bookkeeping for the AI: the dude takes its target as its danger; a defender left dead
    /// or knocked out holds its attacker, one still standing retaliates against the stronger of its danger and the attacker
    /// (_combatai_check_retaliation); damage accumulates; onlookers who perceive the defender engage, and one that sees a
    /// friend die without perceiving the killer remembers the corpse (_combatai_notify_onlookers).
    /// </summary>
    private void AfterAttack(CombatantState attacker, CombatantState defender, int damage)
    {
        _hostileEngagementOccurred = true;
        if (attacker != defender) attacker.LastTarget = defender.Id;
        if (attacker.IsPlayer) attacker.WhoHitMe = defender.Id;
        if (attacker.Team != defender.Team)
        {
            if (!defender.Alive || defender.KnockedOut) defender.WhoHitMe = attacker.Id;
            else if (defender.WhoHitMe is not string danger || CombatAi.Rating(attacker) > CombatAi.Rating(Get(danger))) defender.WhoHitMe = attacker.Id;
        }
        defender.DamageTaken += damage;
        // A passive bystander (a villager) is no onlooker for another team's fight; only a blow to itself or its script
        // wakes it. Wild pack critters sharing TEAM_ARROYO_GECKO (49) do wake when they witness a packmate attacked.
        foreach (CombatantState onlooker in _combatants.Where(c => c.Alive && !c.Engaging
            && (!c.Passive || c == defender || (c.Team == defender.Team && c.Team == ArroyoGeckoProfile.Team && attacker.Team != c.Team))))
        {
            if (!CritterSight.WithinPerception(onlooker.Hex, onlooker.Rotation, false, onlooker.Perception, defender.Hex, inCombat: true, SneakOf(defender))) continue;
            if (onlooker.Passive && onlooker.Team == defender.Team && onlooker.Team == ArroyoGeckoProfile.Team)
            {
                onlooker.Passive = false;
                onlooker.WhoHitMe ??= attacker.Id;
            }
            onlooker.Engaging = true;
            if (!defender.Alive && defender.WhoHitMe is string killer
                && !CritterSight.WithinPerception(onlooker.Hex, onlooker.Rotation, false, onlooker.Perception, Get(killer).Hex, inCombat: true, SneakOf(Get(killer))))
                onlooker.FriendlyDead = defender.Id;
        }
        RefreshPerceptionAndJoiners();
    }

    // _set_new_results: the lasting flags stay on the critter; a knockout (re)schedules the wake-up event.
    private void ApplyResults(CombatantState critter, DamageFlags flags)
    {
        if ((flags & DamageFlags.KnockedOut) != 0) critter.WakeAt = GameTime + CriticalRules.KnockoutTicks(critter.Stats.Special.Endurance);
        critter.SetConditions(critter.Conditions | flags & DamageFlags.Results & ~DamageFlags.Dead);
    }

    /// <summary>
    /// CE attackComputeDamage (combat.cc:4633-4659) + actionKnockdown (actions.cc:102-154, 400-423):
    /// unarmed (punch &amp; kick), melee, and explosive hits push a living, mobile defender back by
    /// <c>damage / (WeaponKnockback ? 5 : 10)</c> hexes along the attack vector, stopping before any obstacle,
    /// living critter or exit grid. Critical knockdowns stay Prone; non-critical knockbacks fall and recover.
    /// </summary>
    private void ApplyKnockback(CombatantState actor, CombatantState target, int damage)
    {
        if (target.Immobile || target.NoKnockback) return;
        bool eligible = actor.Weapon.AddsMeleeDamage || actor.Weapon.DamageType == DamageType.Explosion;
        if (!eligible) return;
        bool hasStonewall = false;
        if (target.IsPlayer && target.Stats.Perks.Has(FalloutRemake.Runtime.Perk.Stonewall))
        {
            hasStonewall = true;
            if (_random.Between(0, 100) < 50) return;
        }
        int divisor = actor.Weapon.WeaponPerk == FalloutRemake.Runtime.Perk.WeaponKnockback ? 5 : 10;
        int distance = Math.Min(6, damage / divisor);
        if (hasStonewall) distance /= 2;
        if (distance <= 0) return;

        int direction = OriginalStraightPath.RotationTo(actor.Hex, target.Hex);
        int fromHex = target.Hex, current = fromHex, moved = 0;
        for (int step = 0; step < distance; step++)
        {
            if (FalloutGrid.Neighbor(current, direction) is not int next || !Movement.Passable(next, target))
                break;
            current = next;
            moved++;
        }
        if (moved <= 0) return;
        target.Hex = current;
        _log.Add(new CombatantKnockedBack(target.Id, fromHex, current, moved, target.Prone));
    }

    private void StandUp(CombatantState combatant)
    {
        // Quick Recovery gets the dude up for 1 AP.
        int cost = combatant.IsPlayer && combatant.Stats.Perks.Has(FalloutRemake.Runtime.Perk.QuickRecovery) ? 1 : CriticalRules.StandUpActionPoints;
        int spent = Math.Min(cost, combatant.ActionPoints);
        combatant.ActionPoints -= spent;
        combatant.SetConditions(combatant.Conditions & ~DamageFlags.KnockedDown);
        _log.Add(new StoodUp(combatant.Id, spent));
    }

    // _combat_over gets the prone dude up; the project lets every survivor's knockdown, knockout and lost turn end with the fight.
    private void EndConditions()
    {
        _overwatch.Clear();
        foreach (CombatantState combatant in _combatants) { combatant.SetConditions(combatant.Conditions & DamageFlags.Crippled); combatant.Rejoining = false; combatant.Acting = false; }
    }

    private void Sting(CombatantState attacker, CombatantState target)
    {
        int needed = target.Stats.Special.Luck + PoisonRules.StingLuckModifier, luck = _random.Between(1, 10);
        if (luck <= needed) { _log.Add(new PoisonChecked(attacker.Id, target.Id, luck, needed, false, 0, 0, target.Poison.Level)); return; }
        int rolled = _random.Between(PoisonRules.StingMin, PoisonRules.StingMax), absorbed = PoisonRules.Absorb(rolled, target.PoisonResistance);
        target.SetPoison(target.Poison.Add(absorbed));
        _log.Add(new PoisonChecked(attacker.Id, target.Id, luck, needed, true, rolled, absorbed, target.Poison.Level));
    }

    // _combat_sequence adds 5 s of game time after every round; due poison events then cost HP, which can kill, and due
    // knockout events leave the sleeper knocked down (knockoutEventProcess).
    private void RoundElapsed()
    {
        GameTime += PoisonRules.CombatRoundTicks;
        // Drug events due by now change the player's SPECIAL (CE DRUG queue events keep running through a fight).
        if (_combatants.FirstOrDefault(c => c.IsPlayer) is { } drugged)
            foreach (SavedDrugEvent due in _playerDrugEvents.Where(e => e.DueTick <= GameTime).OrderBy(e => e.DueTick).ToArray())
            {
                ChangePlayerSpecial(drugged, due.Stat, due.Amount);
                _playerDrugEvents.Remove(due);
            }
        // The sneak events due by now roll Sneak again (sneakEventProcess from the queue).
        while (PlayerSneak.Active && SneakNext <= GameTime && _combatants.FirstOrDefault(c => c.IsPlayer) is { } dude)
        {
            var (working, wait) = SneakRules.Check(PlayerSneak.Skill, dude.Stats.CriticalChance, SneakNext, _random);
            PlayerSneak = PlayerSneak with { Working = working }; SneakNext += wait;
        }
        foreach (CombatantState combatant in _combatants.Where(c => c.Alive && c.Poison.Active))
        {
            combatant.SetPoison(combatant.Poison.AdvanceRound(out int lost));
            if (lost == 0) continue;
            combatant.HitPoints = Math.Max(0, combatant.HitPoints - lost);
            _log.Add(new PoisonDamage(combatant.Id, lost, combatant.HitPoints, combatant.Poison.Level));
            if (!combatant.Alive) { _log.Add(new CombatantDied(combatant.Id, PoisonKiller, 0)); CheckOver(); }
        }
        if (_over) return;
        foreach (CombatantState sleeper in _combatants.Where(c => c.InFight && c.KnockedOut && c.WakeAt <= GameTime))
        {
            sleeper.SetConditions(sleeper.Conditions & ~DamageFlags.KnockedOut | DamageFlags.KnockedDown);
            // The dude never left the list; a critter sits out as a non-combatant until _combat_add_noncoms takes it back.
            sleeper.Rejoining = !sleeper.IsPlayer;
            _log.Add(new WokeUp(sleeper.Id));
        }
    }
    public const string PoisonKiller = "poison", TrapKiller = "trap", ExplosionKiller = "explosion", GooKiller = "toxic-goo";

    /// <summary>
    /// Detonates a placed explosive at <paramref name="centerHex"/> during the fight (CE _queue_do_explosion / _action_explode):
    /// every living combatant within <paramref name="radius"/> hexes takes explosion damage (40..80 + Demolition Expert bonus)
    /// reduced by its Explosion DT and DR. As CE's _report_explosion (the dude is the source), the survivors hold the player as
    /// their danger and the kills give him their experience (<see cref="ExplosionKiller"/>), none if the blast killed him.
    /// </summary>
    public CombatEvent[] ApplyExplosion(int centerHex, int radius, int minDamage, int maxDamage, int bonusDamage = 0)
    {
        if (_over) return Array.Empty<CombatEvent>();
        if (Active is { PlayerControlled: true }) InvalidateMovementUndo();
        int start = _log.Count;
        var hits = new List<ExplosionHit>();
        CombatWeapon blast = CombatWeapon.Unarmed(DamageType.Explosion);
        foreach (CombatantState victim in _combatants.Where(c => c.InFight && c.Alive && FalloutGrid.Distance(centerHex, c.Hex) <= radius).ToArray())
        {
            int roll = _random.Between(minDamage, maxDamage) + bonusDamage;
            int threshold = victim.Stats.Threshold(DamageType.Explosion);
            int resistance = victim.Stats.Resistance(DamageType.Explosion);
            int damage = DamageCalculator.Apply(roll, blast, threshold, resistance);
            victim.HitPoints = Math.Max(0, victim.HitPoints - damage);
            hits.Add(new ExplosionHit(victim.Id, roll, damage, victim.HitPoints));
        }
        _log.Add(new ExplosionTriggered(centerHex, radius, hits.ToArray()));
        // _report_explosion with the dude as source (_queue_do_explosion_ passes gDude): each survivor of another team holds him
        // as its danger (_critter_set_who_hit_me), and the kills give him their experience unless the blast killed him too.
        CombatantState? dude = _combatants.FirstOrDefault(c => c.IsPlayer);
        bool dudeAlive = dude?.Alive == true;
        foreach (ExplosionHit hit in hits)
        {
            CombatantState victim = Get(hit.TargetId);
            if (victim.IsPlayer) { if (!victim.Alive) _log.Add(new CombatantDied(victim.Id, ExplosionKiller, 0)); continue; }
            _hostileEngagementOccurred = true;
            if (victim.Alive)
            {
                if (dude != null && victim.Team != dude.Team) { victim.WhoHitMe = dude.Id; victim.Passive = false; }
                continue;
            }
            int experience = dudeAlive && !victim.PartyMember ? victim.Experience : 0;
            _experience += experience;
            _log.Add(new CombatantDied(victim.Id, ExplosionKiller, experience));
        }
        if (hits.Any(h => h.HitPoints == 0)) CheckOver();
        else if (!_over) RefreshPerceptionAndJoiners();
        if (!_over && Active is { Alive: false } deadActor) EndTurn(deadActor);
        return _log.Skip(start).ToArray();
    }

    /// <summary>Spends AP on using an item directly from the active hand in combat (4 AP without Quick Pockets, or 0 if InventoryOpen).</summary>
    public bool SpendItemUseActionPoints()
    {
        if (_over || Active is not { IsPlayer: true } player) return false;
        int cost = InventoryOpen ? 0 : InventoryCost(player);
        if (player.ActionPoints < cost) return false;
        InvalidateMovementUndo();
        player.ActionPoints -= cost;
        return true;
    }

    private readonly Action<CombatantState>? _onTurn;

    private void StartTurn(CombatantState combatant)
    {
        if (combatant.PlayerControlled)
        {
            _movementUndo.Clear();
            _knownMovementOpponents.Clear();
            _movementUndoLocked = false;
        }
        if (!combatant.IsPlayer && combatant.WhoHitMe == null && !combatant.Passive && _combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is { } player
            && combatant.Team != player.Team && CritterSight.WithinPerception(combatant.Hex, combatant.Rotation, false, combatant.Perception, player.Hex, inCombat: true, SneakOf(player))
            && SightWalls?.FullyOccludesBody(combatant.Hex, player.Hex, combatant.Elevation) != true)
        {
            combatant.WhoHitMe = player.Id;
            combatant.Engaging = true;
        }
        // _combat_set_move_all already refilled them; one rejoining after a knockout gets them now (_combat_add_noncoms).
        combatant.ActionPoints = combatant.Stats.MaxActionPoints; combatant.Acting = true;
        _onTurn?.Invoke(combatant);
        _log.Add(new TurnStarted(_round, combatant.Id, combatant.ActionPoints));
    }

    private void EndTurn(CombatantState combatant)
    {
        // The unspent AP stay, and so count as AC, until the next round refills them.
        combatant.Acting = false;
        _log.Add(new TurnEnded(combatant.Id, combatant.ActionPoints, combatant.BonusArmorClass));
        ElapseWorldShare(roundEnd: false);
        BeginNextTurn(first: false);
    }

    private void BeginNextTurn(bool first)
    {
        while (true)
        {
            if (!first)
                do
                {
                    if (++_index >= _order.Length) { NextRound(); if (_over) return; }
                } while (!Get(_order[_index]).InFight);
            first = false;
            CombatantState next = Get(_order[_index]);
            _overwatch.Remove(next.Id);
            // RPU actemvil combat_p_proc, COMBAT_SUBTYPE_TURN: at or below half of max HP (get_critter_stat(35) <=
            // get_critter_stat(7) / 2) the duelist ends the fight, even if the blow that brought him there also inflicted
            // LoseTurn or KnockedOut; then create_object(273) and use_obj_on_obj on himself: a Healing Powder (8–18 HP,
            // clamped by critterAdjustHitPoints, no AP outside the fight).
            if (next.YieldsBelowHalf && next.HitPoints <= next.Stats.MaxHitPoints / 2)
            {
                next.Yielded = true; _hostileEngagementOccurred = true; _log.Add(new CombatantYielded(next.Id, next.HitPoints));
                int powder = HealingDrugProfile.RollHealing(_random), cured = Math.Min(powder, next.Stats.MaxHitPoints - next.HitPoints);
                next.HitPoints += cured;
                _log.Add(new HealingUsed(next.Id, powder, cured, next.HitPoints, 0, GameTime));
                CheckOver(); if (_over) return;
                continue;
            }
            // _combat_turn: knocked out, or its turn lost, it does nothing at all (no script either); the lost turn is used up.
            // None of its AP get spent, so they all keep counting as AC.
            if ((next.Conditions & (DamageFlags.KnockedOut | DamageFlags.LoseTurn)) is var reason and not DamageFlags.None)
            {
                next.SetConditions(next.Conditions & ~DamageFlags.LoseTurn);
                _log.Add(new TurnLost(next.Id, reason, next.BonusArmorClass));
                ElapseWorldShare(roundEnd: false);
                continue;
            }
            // A party member always gets its turn (it needs no danger of its own to act), whoever plays it.
            if (!next.DudeParty && next.WhoHitMe == null && !next.Engaging)
            {
                RefreshPerceptionAndJoiners();
                if (next.WhoHitMe == null && !next.Engaging) continue;
            }
            StartTurn(next);
            next.FreeMove = next.IsPlayer ? 2 * next.Stats.Perks.Rank(FalloutRemake.Runtime.Perk.BonusMove) : 0;
            if (next.Prone) StandUp(next);
            return;
        }
    }

    /// <summary>A map critter outside the fight walked (backlog #19): the fight's movement and shots see it where it now stands.</summary>
    internal void RelocateBystander(string key, int fromHex, int toHex) => Movement.Bystanders.Relocate(key, fromHex, toHex);

    internal void ApplyCaveInDeath()
    {
        if (_combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is not { } player) return;
        player.HitPoints = 0;
        if (player.Alive) return;
        _log.Add(new CombatantDied(player.Id, ExplosionKiller, 0));
        CheckOver();
    }

    // Backlog #19: each turn slot that passes hands the world its proportional share of the round's 5 s; the round's end hands
    // the rest, so a full round gives the world exactly CombatRoundTicks, as the fight's own clock (RoundElapsed) counts it.
    private void ElapseWorldShare(bool roundEnd)
    {
        if (WorldElapsed == null || _over) return;
        int slots = Math.Max(1, _order.Length);
        int cumulative = roundEnd ? PoisonRules.CombatRoundTicks
            : (int)((long)PoisonRules.CombatRoundTicks * Math.Min(_index + 1, slots) / slots);
        int ticks = cumulative - _worldTicksGiven;
        if (ticks <= 0) return;
        _worldTicksGiven = cumulative;
        IReadOnlyDictionary<string, int[]> walked = WorldElapsed(this, ticks);
        if (walked.Count == 0) return;
        _log.Add(new WorldTimeElapsed(ticks, walked.Keys.ToArray(), walked));
        // A creature that walked into sight of the fight may join it now (as a late joiner) under the usual perception rules.
        RefreshPerceptionAndJoiners();
    }

    /// <summary>Dynamically adds a living combatant on the same elevation to the ongoing fight (backlog #29).</summary>
    public bool TryJoinCombatant(CombatantState newcomer)
    {
        ArgumentNullException.ThrowIfNull(newcomer);
        if (_over || !newcomer.Alive || newcomer.Elevation != Movement.Navigation.Elevation) return false;
        if (_combatants.Any(c => c.Id == newcomer.Id || (c.Alive && c.Hex == newcomer.Hex))) return false;
        if (Active is { PlayerControlled: true } active && newcomer.Team != active.Team) InvalidateMovementUndo();
        if (_combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is { } player && newcomer.Team != player.Team)
        {
            newcomer.WhoHitMe ??= player.Id;
            newcomer.Engaging = true;
        }
        newcomer.Rejoining = true;
        newcomer.ActionPoints = newcomer.Stats.MaxActionPoints;
        _combatants.Add(newcomer);
        Movement.RegisterCombatant(newcomer.Id);
        LineOfFire.RegisterCombatant(newcomer.Id);
        _hostileEngagementOccurred = true;
        _log.Add(new CombatantJoined(newcomer.Id, newcomer.Hex));
        return true;
    }

    private void RefreshPerceptionAndJoiners()
    {
        if (_refreshingJoiners || _over) return;
        _refreshingJoiners = true;
        try
        {
            if (_combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is not { } player) return;
            foreach (CombatantState c in _combatants.Where(c => c.InFight && c.Team != player.Team && c.WhoHitMe == null && !c.Engaging && !c.Passive))
            {
                if (!CritterSight.WithinPerception(c.Hex, c.Rotation, false, c.Perception, player.Hex, inCombat: true, SneakOf(player))) continue;
                if (!HasClassicAndMeasuredSight(c, c.Hex, player)) continue;
                if (Movement.Path(c, h => FalloutGrid.Distance(h, player.Hex) <= Math.Max(1, Range(c))) == null) continue;
                if (Active is { PlayerControlled: true }) InvalidateMovementUndo();
                c.WhoHitMe = player.Id;
                c.Engaging = true;
                _hostileEngagementOccurred = true;
            }
            _joinPerceivingHostiles?.Invoke(this);
        }
        finally { _refreshingJoiners = false; }
    }

    /// <summary>
    /// _combat_add_noncoms at each round's sequence: _combatai_want_to_join runs every noncombatant's combat_p_proc
    /// (fixed_param 5) before it decides; the world plays the scripts it ports here (Smiley's team, Yellow joining).
    /// </summary>
    internal Action<CombatantState>? WantToJoin { get; set; }

    // _combat_sequence: last round's late joiners take their sorted place; the round's time passes; whoever woke now waits
    // outside the order and acts after everyone else this round (_combat_add_noncoms at the next sequence).
    private void NextRound()
    {
        ElapseWorldShare(roundEnd: true);
        _worldTicksGiven = 0;
        if (WantToJoin is { } wantToJoin)
            foreach (CombatantState noncombatant in _combatants.Where(c => c.InFight && !c.IsPlayer && !c.ParticipatingInCombat).ToArray()) wantToJoin(noncombatant);
        RefreshPerceptionAndJoiners();
        foreach (CombatantState combatant in _combatants) combatant.Rejoining = false;
        // Disengaging creatures leave the list for good (want_to_join refuses them); _combat_should_end then ends a fight
        // with no enemy of the player left in it. CE tests maneuver == CRITTER_MANEUVER_DISENGAGING: one also fleeing or
        // engaging stays in the list (it still wants to stop, so the dude may end the fight).
        foreach (CombatantState leaving in _combatants.Where(c => c.InFight && !c.IsPlayer && c.Disengaging && !c.Fleeing && !c.Engaging))
        {
            leaving.Disengaged = true;
            _log.Add(new CombatantDisengaged(leaving.Id, leaving.HitPoints));
        }
        CheckOver(); if (_over) return;
        RoundElapsed();
        if (_over) return;
        _round++;
        _reactedThisRound.Clear();
        _order = CombatInitiative.Order(_combatants.Where(c => !c.Rejoining)).Concat(CombatInitiative.Order(_combatants.Where(c => c.Rejoining))).ToArray();
        _index = 0;
        RefillActionPoints();
    }

    // _combat_set_move_all: every combatant in the fight's list gets its full AP at the round's start. Knocked out creatures
    // and those waiting to rejoin sit outside the list and keep what they had.
    private void RefillActionPoints()
    {
        foreach (CombatantState c in _combatants.Where(c => c.InFight && !c.Rejoining && !(c.KnockedOut && !c.IsPlayer)))
            c.ActionPoints = c.Stats.MaxActionPoints;
    }

    // CE checks the end of a fight once an attack is displayed (_combat_should_end at the turn's end): while a blast is
    // still being worked out (the defender may already be dead), the check waits for it, so a critter outside the fight it
    // strikes is in the list by then.
    private int _endHolds;
    private bool _endDue;
    private void HoldEnd() => _endHolds++;
    private void ReleaseEnd()
    {
        if (--_endHolds > 0 || !_endDue) return;
        _endDue = false;
        CheckOver();
    }

    private void CheckOver()
    {
        if (_over) return;
        if (_endHolds > 0) { _endDue = true; return; }
        RefreshPerceptionAndJoiners();
        if (_smartEndRules && _hostileEngagementOccurred && _combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is { } livePlayer)
        {
            bool hasActiveThreat = _combatants.Any(c => c.InFight && c.Team != livePlayer.Team
                && (c.WhoHitMe != null || c.Engaging)
                && !c.KnockedOut
                && !(c.Fleeing
                    && !CritterSight.WithinPerception(c.Hex, c.Rotation, false, c.Perception, livePlayer.Hex, inCombat: true, SneakOf(livePlayer))
                    && !CritterSight.WithinPerception(livePlayer.Hex, livePlayer.Rotation, false, livePlayer.Perception, c.Hex, inCombat: true, default)));
            if (!hasActiveThreat)
            {
                foreach (CombatantState c in _combatants.Where(c => c.InFight && c.Team != livePlayer.Team).ToArray())
                {
                    if (c.WhoHitMe != null || c.Engaging) _log.Add(new CombatantDisengaged(c.Id, c.HitPoints));
                    c.Disengaged = true;
                }
            }
        }
        CombatantState? defeatedPlayer = _combatants.FirstOrDefault(c => c.IsPlayer && !c.Alive);
        // _combat_should_end reads the combatant list only: a passive critter that never joined (no danger, not engaging) or
        // an unaware one is a noncombatant there (ParticipatingInCombat).
        int[] teams = _combatants.Where(c => c.InFight && c.Team != defeatedPlayer?.Team && (c.IsPlayer || c.ParticipatingInCombat))
            .Select(c => c.Team).Distinct().ToArray();
        if (teams.Length > 1 && defeatedPlayer == null) return;
        _over = true; _winner = teams.Length == 1 ? teams[0] : null;
        EndConditions();
        _log.Add(new CombatEnded(_winner, _experience));
    }
}

/// <summary>
/// Placeholder turn for non-player combatants until the tactical AI (roadmap AI-001): close in on the nearest living
/// enemy and attack while AP last, then end the turn. Uses only the public preview/execute contract.
/// </summary>
public static class ProvisionalMeleeBehavior
{
    public static CombatEvent[] TakeTurn(CombatSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        CombatantState actor = session.Active ?? throw new InvalidOperationException("The fight is over.");
        if (actor.IsPlayer) throw new InvalidOperationException("The player's turn is never automated.");
        var events = new List<CombatEvent>();
        for (int guard = 0; guard < 64 && session.Active == actor; guard++)
        {
            CombatantState? enemy = session.Combatants.Where(c => c.InFight && c.Team != actor.Team)
                .OrderBy(c => CombatResolver.Reach(actor, c)).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault();
            CombatActionResult result;
            CombatActionPreview attack = enemy == null ? CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, actor.ActionPoints)
                : session.Preview(CombatActionProposal.Attack(actor.Id, enemy.Id));
            if (attack.Status == CombatActionStatus.Ready) result = session.Execute(CombatActionProposal.Attack(actor.Id, enemy!.Id));
            else if (!actor.Immobile && attack.Status == CombatActionStatus.OutOfRange
                && session.Movement.Path(actor, h => FalloutGrid.Distance(h, enemy!.Hex) <= actor.Weapon.Range) is { Length: > 0 } path
                && actor.StepsAffordable(path.Length) is > 0 and int steps)
                result = session.Execute(CombatActionProposal.Move(actor.Id, path[steps - 1]));
            else result = session.Execute(CombatActionProposal.EndTurn(actor.Id));
            events.AddRange(result.Events);
            if (result.Status != CombatActionStatus.Ready) { events.AddRange(session.Execute(CombatActionProposal.EndTurn(actor.Id)).Events); break; }
        }
        return events.ToArray();
    }
}

/// <summary>What _combatai_msg needs from the world: combatai.msg's lines and the dice that pick them.</summary>
public sealed class CombatTaunts(Func<int, string?> message, ICombatRandom random)
{
    public Func<int, string?> Message { get; } = message ?? throw new ArgumentNullException(nameof(message));
    public ICombatRandom Random { get; } = random ?? throw new ArgumentNullException(nameof(random));
}
