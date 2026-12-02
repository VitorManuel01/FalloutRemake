using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public enum CombatCommitStatus { Ready, NotOver, PlayerDefeated, InvalidFight, StaleSource, AlreadyDefeated }
/// <summary>Source critters that notice the player at its current location; the nearest one starts the fight.</summary>
/// <param name="PassiveKeys">Critters that join the fight passive (CE puts every critter in it): they act once hit or hostile.</param>
public sealed record CombatEncounter(ActorLocation Player, string[] FoeKeys, string InitiatorKey, IReadOnlySet<string>? UnawareKeys = null,
    IReadOnlySet<string>? PassiveKeys = null);
/// <summary>What a stretch of exploration time did: poison HP lost (or a lethal event, not applied) and the creatures that wandered.</summary>
public sealed record WorldTimeAdvance(int HitPointsLost, bool Died, PoisonState Poison, string[] Wandered);
/// <summary>
/// A source critter killed in a won fight: its record stays intact; the world projects the corpse. Trapped (optional,
/// inside v13): a spear trap killed it, which gives no XP. ByScript (optional): a script's kill_critter killed a critter it
/// had just created (argarden's Kill_Brat), which gives no XP either.
/// </summary>
public sealed record DefeatedCritter([property: JsonRequired] int Map, [property: JsonRequired] string Key, [property: JsonRequired] int Pid,
    [property: JsonRequired] int Elevation, [property: JsonRequired] int Hex, bool Trapped = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ByScript = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PartyKiller { get; init; }
    /// <summary>KLA-001: the XP Smiley's death gave (0 or his PRO's), written only for him: geckos kill him too.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Experience { get; init; }
}
/// <summary>
/// A living source critter standing away from its MAP record (left behind by a fight the player left, or wandered off):
/// the world projects its hex, HP and facing.
/// </summary>
public sealed record SurvivingCritter([property: JsonRequired] int Map, [property: JsonRequired] string Key, [property: JsonRequired] int Pid,
    [property: JsonRequired] int Elevation, [property: JsonRequired] int Hex, [property: JsonRequired] int HitPoints, [property: JsonRequired] int Rotation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] DamageFlags Crippled = DamageFlags.None);

/// <summary>
/// Outcome of won fights in the live world (roadmap COM-004), saved in checkpoint v10 (<see cref="SavedCombat"/>).
/// </summary>
public sealed partial class WorldSession
{
    private readonly Dictionary<(int Map, string Key), DefeatedCritter> _defeated = new();
    private readonly Dictionary<(int Map, string Key), SurvivingCritter> _survivors = new();
    private int _combatExperience;
    public IReadOnlyList<SurvivingCritter> Survivors => _survivors.Values.OrderBy(s => s.Map).ThenBy(s => s.Key, StringComparer.Ordinal).ToArray();
    public int CombatExperience => _combatExperience;
    // Damage is what persists between fights: a level-up raises max HP and, as CE critterAdjustHitPoints, current HP alike.
    private int _playerDamage;
    public int Level => CharacterProgression.Level(Experience);
    public int MaxHitPoints => CharacterProgression.MaxHitPoints(Character.WithPerks(_perks), Level);
    public int HitPoints => MaxHitPoints - _playerDamage;

    /// <summary>Player HP when hurt; null means unhurt. Healing comes from level-ups and drugs (<see cref="UseDrug"/>).</summary>
    public int? PlayerHitPoints => _playerDamage == 0 ? null : HitPoints;
    public bool HasCombatOutcome => _defeated.Count != 0 || _survivors.Count != 0 || _playerDamage != 0 || _poison.Active
        || Radiation != 0 || _playerCrippled != DamageFlags.None || _goo != NoGooEffects;
    // The dude's poison (radscorpion stings): it runs on game time, in combat rounds and in exploration (AdvanceTime).
    private PoisonState _poison;
    public PoisonState Poison => _poison;
    // The game clock (CE gGameTime): it starts at 302400 ticks on day 0; exploration adds a tick per 100 ms, fights 5 s a round.
    private long _gameTime = CriticalRules.GameStartTicks;
    public long GameTime => _gameTime;
    // Crippled limbs outlast fights (CE keeps them in combat.results until a doctor treats them).
    private DamageFlags _playerCrippled;
    public DamageFlags PlayerCrippled => _playerCrippled;

    /// <summary>
    /// Exploration game time (CE: one tick per 100 ms outside combat). Due poison events cost HP; a lethal one is reported
    /// (Died) without applying anything, so the caller ends the game as a lost fight does. With <paramref name="random"/>,
    /// the creatures of the current map wander (WorldWander); <paramref name="reserved"/> are hexes the walking player is
    /// about to enter, which wanderers treat like the player's own hex.
    /// </summary>
    public WorldTimeAdvance AdvanceTime(int ticks, ICombatRandom? random = null, IReadOnlyCollection<int>? reserved = null, ICombatRandom? sneakRandom = null)
    {
        if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
        _wanderTrapEvents.Clear();
        if (InCombat || ticks == 0) return new(0, false, _poison, Array.Empty<string>());
        PoisonState next = _poison.Advance(ticks, out int lost);
        if (lost > 0 && lost >= HitPoints) return new(lost, true, next, Array.Empty<string>());
        _poison = next; _playerDamage += lost;
        long minute = _gameTime / 600;
        _gameTime = Math.Min(_gameTime + ticks, CriticalRules.GameEndTicks - 1);
        // mapUpdateEventProcess: the map scripts' map_update_p_proc every 600 ticks (Sulik's is the one with an effect here).
        if (_gameTime / 600 != minute) RunSulikMapUpdate();
        AdvanceRatCollapse(_gameTime);
        if (HitPoints <= 0) return new(lost, true, _poison, Array.Empty<string>());
        ProcessDrugEvents(_gameTime);
        // KLA-001 slice 29: the radiation queue and the midnight checks (WorldRadiation).
        if (AdvanceRadiation(_gameTime)) return new(lost, true, _poison, Array.Empty<string>());
        AdvanceSneak(sneakRandom ?? random);
        UpdateMorlisFlintWatch();
        UpdateCameronGreeting();
        string[] moved = random == null ? Array.Empty<string>()
            : Wander(ticks, random, reserved)
                .Concat(AdvanceVillageStrolls(ticks, random, reserved))
                .Concat(AdvanceGeckoPatrols(ticks, random, reserved))
                .Concat(AdvanceKlamathAmbient(ticks, random, reserved))
                .ToArray();
        if (AdvanceTorrDiversion(reserved) is { } torr) moved = moved.Append(torr).ToArray();
        return new(lost, false, _poison, moved);
    }
    public IReadOnlyList<DefeatedCritter> Defeated => _defeated.Values.OrderBy(d => d.Map).ThenBy(d => d.Key, StringComparer.Ordinal).ToArray();
    public int DefeatedCount => _defeated.Count;
    public bool IsDefeated(int map, string key) => _defeated.ContainsKey((map, key));

    // The open fight (if any): its creatures block where they stand, not on their source hex.
    private CombatSession? _activeFight;
    private int _activeFightMap;
    public bool InCombat => _activeFight is { Turn.Over: false };

    // A corpse keeps its source identity at the hex where it fell and no longer blocks movement;
    // a creature of the open fight is projected to its current hex, so exploration routes agree with the fight.
    private MapObject DefeatedObject(int map, MapObject source)
    {
        if (_defeated.TryGetValue((map, source.Key), out DefeatedCritter? dead))
            return source with { Header = source.Header with { Tile = dead.Hex, Flags = source.Header.Flags | HexNavigation.NoBlock } };
        if (_activeFight != null && map == _activeFightMap && _activeFight.Combatants.FirstOrDefault(c => !c.IsPlayer && c.Id == source.Key) is { } live)
            return source with
            {
                Header = source.Header with
                {
                    Tile = live.Hex,
                    // CombatMovement models living combatants as 1-hex blockers so melee fighters can step into
                    // range 1 beside multihex foes (Mr. Handy, Brahmin, Sentry Bot). Mirror that in DoorSession
                    // while the fight is open so TempleTravel.MoveTo / Arrive never rejects valid combat steps.
                    Flags = live.Alive ? (source.Header.Flags & ~HexNavigation.Multihex) : (source.Header.Flags | HexNavigation.NoBlock)
                }
            };
        if (_survivors.TryGetValue((map, source.Key), out SurvivingCritter? standing))
            return source with { Header = source.Header with { Tile = standing.Hex, Rotation = standing.Rotation },
                State = new Dictionary<string, int>(source.State) { ["hp"] = standing.HitPoints } };
        return source;
    }

    /// <summary>Drops the open fight without applying it (load, reset or a refused outcome).</summary>
    public void AbandonCombat() { _activeFight = null; _fightLoads = null; _fightItems.Clear(); DropFightTraps(); AbandonTempleDuel(); }

    public CombatCommitStatus CommitCombat(CombatSession fight)
    {
        ArgumentNullException.ThrowIfNull(fight);
        if (!fight.Turn.Over) return CombatCommitStatus.NotOver;
        if (!ReferenceEquals(fight, _activeFight) && fight.Combatants.Any(c => CompanionAt(CurrentMap, c.Id) != null))
            return CombatCommitStatus.InvalidFight;
        var fightLoads = ReferenceEquals(fight, _activeFight) ? _fightLoads : null;
        var fightTraps = ReferenceEquals(fight, _activeFight) ? _fightTraps : null;
        var fightGoo = ReferenceEquals(fight, _activeFight) ? _fightGoo : null;
        // The damage_p_proc of the last blows (GVAR 7, provoked geckos) run before the destroy_p_proc of the dead.
        if (ReferenceEquals(fight, _activeFight) && !ReferenceEquals(fight, _duelFight))
        {
            ProcessFightDamage(fight);
            AdvanceRatCollapse(fight.GameTime);
        }
        if (ReferenceEquals(fight, _activeFight)) { _activeFight = null; _fightLoads = null; DropFightTraps(); }
        CombatantState[] players = fight.Combatants.Where(c => c.IsPlayer).ToArray();
        if (players.Length != 1) return CombatCommitStatus.InvalidFight;
        if (!players[0].Alive) return CombatCommitStatus.PlayerDefeated;
        // Cameron's challenge is fought out: the gate is locked behind both duelists.
        if (!players[0].Poison.Valid || fight.GameTime < _gameTime || (players[0].Conditions & ~DamageFlags.Crippled) != 0) return CombatCommitStatus.InvalidFight;
        if (!FightAmmoValid(players[0]) || !FoeAmmoValid(fight) || !FoeItemsValid(fight)) return CombatCommitStatus.InvalidFight;
        if (ReferenceEquals(fight, _duelFight))
        {
            CombatCommitStatus duel = fight.Left ? CombatCommitStatus.InvalidFight : CommitTempleDuel(fight, players[0]);
            if (duel == CombatCommitStatus.Ready) { _poison = players[0].Poison; _gameTime = fight.GameTime; _playerCrippled = players[0].Conditions; KeepHand(players[0]); CommitFightFirearms(fight, players[0], fightLoads); KeepFightSneak(fight); }
            return duel;
        }
        var roots = Current.Map.ObjectLayers.SelectMany(l => l.Objects).Concat(ExtraPartyActors(CurrentMap)).ToDictionary(o => o.Key, StringComparer.Ordinal);
        var dead = new List<DefeatedCritter>();
        var standing = new List<SurvivingCritter>();
        foreach (CombatantState foe in fight.Combatants.Where(c => !c.IsPlayer))
        {
            bool escort = IsSmileyCombatant(CurrentMap, foe.Id) || IsYellowAlly(CurrentMap, foe.Id);
            if (!roots.TryGetValue(foe.Id, out MapObject? source) || SulikAwayFromHome(CurrentMap, foe.Id) || source.Header.Pid != foe.Pid
                || source.Header.Elevation != foe.Elevation && !escort || (source.Header.Pid >> 24) != 1) return CombatCommitStatus.StaleSource;
            if (IsDefeated(CurrentMap, foe.Id)) return CombatCommitStatus.AlreadyDefeated;
            if (escort)
            {
                if (foe.Alive)
                    standing.Add(new SurvivingCritter(CurrentMap, foe.Id, source.Header.Pid, foe.Elevation, foe.Hex, foe.HitPoints, foe.Rotation,
                        foe.Conditions & DamageFlags.Crippled));
                else
                    dead.Add(new DefeatedCritter(CurrentMap, foe.Id, source.Header.Pid, foe.Elevation, foe.Hex)
                        { Experience = fight.Log.OfType<CombatantDied>().FirstOrDefault(d => d.CombatantId == foe.Id)?.Experience ?? 0 });
                continue;
            }
            if (foe.PartyMember)
            {
                if (PartyOutcome(foe, source) is not var (ally, fallen)) return CombatCommitStatus.InvalidFight;
                if (ally != null) standing.Add(ally); else dead.Add(fallen!);
                continue;
            }
            if (!foe.Alive)
            {
                var death = fight.Log.OfType<CombatantDied>().FirstOrDefault(d => d.CombatantId == foe.Id);
                CombatantState? partyKiller = fight.Combatants.FirstOrDefault(c => c.PartyMember && c.Id == death?.KillerId);
                if (partyKiller != null && (death!.Experience != 0 || !ValidPartyKiller(CurrentMap, foe.Elevation, partyKiller.Id)))
                    return CombatCommitStatus.InvalidFight;
                dead.Add(new DefeatedCritter(CurrentMap, foe.Id, source.Header.Pid, foe.Elevation, foe.Hex,
                    death?.KillerId == CombatSession.TrapKiller) { PartyKiller = partyKiller?.Id });
            }
            // Alive after the fight: left behind by the player's Enter, gone from the fight on its own (disengaged),
            // never engaged in this manual fight, or incapacitated (KnockedOut) when the last conscious threat fell.
            else if (fight.Left || foe.Disengaged || (foe.WhoHitMe == null && !foe.Engaging) || (foe.Conditions & DamageFlags.KnockedOut) != 0)
            {
                if (foe.WhoHitMe != null || foe.Engaging || _survivors.ContainsKey((CurrentMap, foe.Id))
                    || foe.Hex != source.Header.Tile || foe.Rotation != source.Header.Rotation
                    || foe.HitPoints != foe.Stats.MaxHitPoints || (foe.Conditions & DamageFlags.Crippled) != 0)
                    standing.Add(new SurvivingCritter(CurrentMap, foe.Id, source.Header.Pid, foe.Elevation, foe.Hex, foe.HitPoints, foe.Rotation,
                        foe.Conditions & DamageFlags.Crippled));
            }
            else return CombatCommitStatus.InvalidFight;
        }
        int awarded = fight.Log.OfType<CombatantDied>().Sum(d => d.Experience);
        if (awarded != fight.Turn.ExperienceAwarded || awarded < 0) return CombatCommitStatus.InvalidFight;
        // Doses taken in the fight use up carried Healing Powder units, checked before anything is applied.
        HealingUsed[] taken = fight.Log.OfType<HealingUsed>().Where(h => h.CombatantId == players[0].Id).ToArray();
        int doses = taken.Length;
        CarriedItem[] powders = HealingCarried();
        if (doses > powders.Sum(p => p.Quantity) || !GooBootsAvailable(fightGoo) || !RadiationDrugsAvailable(fight, players[0].Id))
            return CombatCommitStatus.InvalidFight;

        foreach (CarriedItem powder in powders)
        {
            int take = Math.Min(doses, powder.Quantity);
            if (take > 0 && _areas[powder.Map].Items.ConsumeCarried(powder.OwnerKey, powder.Source.Key, take) != ItemUseStatus.Ready)
                throw new InvalidOperationException("Checked Healing Powder could not be used up.");
            doses -= take;
        }
        foreach (DefeatedCritter critter in dead) { _defeated.Add((critter.Map, critter.Key), critter); _survivors.Remove((critter.Map, critter.Key)); }
        if (PrologueWorldMap.KlamathMaps.Contains(CurrentMap))
        {
            var deathLog = fight.Log.OfType<CombatantDied>().ToArray();
            RunDeathScripts(dead.OrderBy(d => Array.FindIndex(deathLog, e => e.CombatantId == d.Key)).Select(d => (d.Map, d.Key)), key =>
            {
                var killer = deathLog.FirstOrDefault(e => e.CombatantId == key)?.KillerId;
                return killer == "player" || killer == CombatSession.ExplosionKiller && fight.Combatants.Single(c => c.Id == key).WhoHitMe == "player";
            });
        }
        else RunDeathScripts(dead.Select(d => (d.Map, d.Key)));
        foreach (SurvivingCritter critter in standing) _survivors[(critter.Map, critter.Key)] = critter;
        SettleSmileyAfterCombat(dead, standing);
        RememberSulikCombatPosition();
        _combatExperience += awarded; GainExperience(awarded);
        _playerDamage = players[0].Stats.MaxHitPoints - players[0].HitPoints;
        _poison = players[0].Poison;
        SettleFightRadiation(fight, players[0].Id);
        _gameTime = fight.GameTime; _playerCrippled = players[0].Conditions; KeepHand(players[0]);
        // The doses' timed effects start when each was taken; those already due by the fight's end apply now.
        foreach (HealingUsed dose in taken) TakeHealingPowderPenalty(Math.Max(dose.GameTime, CriticalRules.GameStartTicks));
        ProcessDrugEvents(_gameTime);
        CommitFightFirearms(fight, players[0], fightLoads);
        CommitFoeItems(fight);
        CommitFightTraps(fightTraps); KeepFightSneak(fight);
        ApplyGooEffects(fightGoo);
        AdvanceTorrDiversion();
        return CombatCommitStatus.Ready;
    }


    /// <summary>Carried Healing Powder units in a fixed order (map, owner, source key): the order fights use them up.</summary>
    private CarriedItem[] HealingCarried() => Carried.Where(c => _areas[c.Map].Items.PrototypeOf(c.Source) is var p && HealingDrugProfile.Supported(p))
        .OrderBy(c => c.Map).ThenBy(c => c.OwnerKey, StringComparer.Ordinal).ThenBy(c => c.Source.Key, StringComparer.Ordinal).ToArray();
    public int HealingDoses => HealingCarried().Sum(c => c.Quantity);

    private void ResetCombat()
    {
        ResetKlamathGeckos(); ResetScorpionTails();
        _goo = NoGooEffects; _fightGoo = null;
        _defeated.Clear(); _survivors.Clear(); _combatExperience = 0; _playerDamage = 0; _poison = PoisonState.None; _activeFight = null; ResetWandering();
        _explosionStruck = null; _critterRuns.Clear(); _critterHands.Clear();
        _gameTime = CriticalRules.GameStartTicks; _playerCrippled = DamageFlags.None; ResetHands(); ResetDrugs(); ResetRadiationSickness();
    }

    private SavedCombat CaptureCombat() => new(Defeated.ToArray(), _combatExperience, PlayerHitPoints, _survivors.Count == 0 ? null : Survivors.ToArray(),
        _poison.Active ? new SavedPoison(_poison.Level, _poison.TicksLeft) : null, _gameTime == CriticalRules.GameStartTicks ? null : _gameTime,
        _playerCrippled == DamageFlags.None ? null : (int)_playerCrippled, CaptureHands(),
        _radiation == 0 ? null : _radiation, CaptureKlamathGeckoPelts(), _goo == NoGooEffects ? null : _goo, CaptureRadiationSickness(),
        CaptureCritterUsed(), CaptureCritterHands());

    // Older checkpoints were capped at 64. Admit every living critter authored on the loaded areas (classic CE lets the player attack any critter).
    private int CombatRecordLimit() => 64 + _areas.Values.Sum(a => a.Map.AllObjects.Count(o => (o.Header.Pid >> 24) == 1));

    private void BeginCritterConditions(int map, MapObject source, CombatantState actor)
    {
        if (_survivors.TryGetValue((map, source.Key), out SurvivingCritter? standing)) actor.SetConditions(standing.Crippled);
        else if (IsCanyonRobot(map, source)) actor.SetConditions(DamageFlags.CrippledRightLeg);
    }

    // Atomic with the rest of Restore (runs on the candidate session). Every corpse must be an encounter critter of a
    // restored area lying on geometry it could reach, and the XP must be exactly what those kills award.
    // A killed Cameron (the challenge's lethal outcome) may lie among the corpses besides the encounter creatures.
    private void RestoreCombat(SavedCombat? saved, bool cameronKilled = false)
    {
        ResetCombat();
        if (saved == null) return;
        int recordLimit = CombatRecordLimit();
        if (saved.Defeated is not { } defeated || defeated.Length > recordLimit || saved.Experience < 0 || saved.PlayerHitPoints is < 1)
            throw new InvalidDataException("Checkpoint combat outcome is malformed.");
        int experience = 0;
        foreach (DefeatedCritter dead in defeated)
        {
            if (dead?.Key == null || _defeated.ContainsKey((dead.Map, dead.Key)) || !_areas.TryGetValue(dead.Map, out WorldArea? area))
                throw new InvalidDataException("Checkpoint corpse is duplicated or outside the restored areas.");
            MapObject? source = CompanionActor(dead.Map, dead.Key) ?? area.Map.ObjectLayers.SelectMany(l => l.Objects).FirstOrDefault(o => o.Key == dead.Key);
            Prototype? prototype = source == null ? null : PartyActorPrototype(dead.Map, source) ?? area.Map.Prototypes.FirstOrDefault(p => p.Pid == dead.Pid);
            bool cameronNode = dead.Map == 3 && (source?.Offset == 425776 || (source?.Header.Elevation == 2 && source?.Header.Tile == 13728 && source?.Header.Pid == 16777490));
            bool cameron = cameronKilled && cameronNode;
            bool party = source != null && PartyCritter(dead.Map, source);
            bool smiley = source != null && IsCaveSmiley(dead.Map, source);
            bool livingMapCritter = source != null && (source.Header.Pid >> 24) == 1 && !IsPreexistingDeadCritter(source) && !cameronNode;
            if (source == null || prototype == null || SulikAwayFromHome(dead.Map, dead.Key) || source.Header.Pid != dead.Pid
                || !(EncounterPids.Contains(dead.Pid) || cameron || ScriptCombatant(dead.Map, source) || party || smiley
                    || IsDebugKlamathTrainingSource(area.Map, source) || livingMapCritter)
                || source.Header.Elevation != dead.Elevation && !smiley || dead.Elevation is < 0 or > 2 || !HexNavigation.Valid(dead.Hex)
                || (source.Header.Flags & HexNavigation.Hidden) != 0
                || dead.Experience is int escortXp && (!smiley || escortXp != 0 && escortXp != CritterPrototypeData.Read(prototype).Experience)
                || smiley && (dead.Experience == null || dead.Trapped || dead.ByScript || dead.PartyKiller != null))
                throw new InvalidDataException("Checkpoint corpse does not match an encounter critter of its MAP.");
            HexNavigation navigation = area.Doors.Navigation(dead.Elevation);
            if (navigation.IsExit(dead.Hex) || navigation.BlockersAt(dead.Hex).Any(b => b.FidType != 1 && !b.IsDoor && !IsRatRubble(b.Key)))
                throw new InvalidDataException("Checkpoint corpse lies on geometry no critter can stand on.");
            if (dead.ByScript && SpawnedCritter(dead.Map, dead.Key) is not { Unscripted: true })
                throw new InvalidDataException("Checkpoint script kill does not match a script-created critter.");
            if (dead.PartyKiller is { } killer && (dead.Trapped || dead.ByScript || party || !ValidPartyKiller(dead.Map, dead.Elevation, killer)))
                throw new InvalidDataException("Checkpoint party kill does not match a party member on the corpse's elevation.");
            if (dead.Experience is int recorded) experience += recorded;
            else if (!dead.Trapped && !dead.ByScript && !party && dead.PartyKiller == null)
                experience += CritterPrototypeData.Read(prototype).Experience;
            _defeated.Add((dead.Map, dead.Key), dead);
        }
        if (experience != saved.Experience) throw new InvalidDataException("Checkpoint combat experience differs from its defeated critters.");
        _combatExperience = experience;
        // Survivors: living encounter critters of a restored area, standing where a critter can stand, one per hex.
        if (saved.Survivors != null && saved.Survivors.Length > recordLimit) throw new InvalidDataException("Checkpoint survivors are malformed.");
        foreach (SurvivingCritter alive in saved.Survivors ?? Array.Empty<SurvivingCritter>())
        {
            if (alive?.Key == null || _survivors.ContainsKey((alive.Map, alive.Key)) || _defeated.ContainsKey((alive.Map, alive.Key))
                || !_areas.TryGetValue(alive.Map, out WorldArea? area) || alive.Rotation is < 0 or > 5 || !HexNavigation.Valid(alive.Hex)
                || (alive.Crippled & ~DamageFlags.Crippled) != 0
                || _survivors.Values.Any(s => s.Map == alive.Map && s.Elevation == alive.Elevation && s.Hex == alive.Hex))
                throw new InvalidDataException("Checkpoint survivor is duplicated, already dead or outside the restored areas.");
            MapObject? source = CompanionActor(alive.Map, alive.Key) ?? area.Map.ObjectLayers.SelectMany(l => l.Objects).FirstOrDefault(o => o.Key == alive.Key);
            Prototype? prototype = source == null ? null : PartyActorPrototype(alive.Map, source) ?? area.Map.Prototypes.FirstOrDefault(p => p.Pid == alive.Pid);
            bool escortSurvivor = source != null && IsCaveSmiley(alive.Map, source);
            bool livingMapCritter = source != null && (source.Header.Pid >> 24) == 1 && !IsPreexistingDeadCritter(source);
            if (source == null || prototype == null || SulikAwayFromHome(alive.Map, alive.Key) || source.Header.Pid != alive.Pid
                || !(EncounterPids.Contains(alive.Pid) || ScriptCombatant(alive.Map, source) || PartyCritter(alive.Map, source) || escortSurvivor
                    || AmbientWalker(alive.Map, source) || IsDebugKlamathTrainingSource(area.Map, source) || livingMapCritter)
                || source.Header.Elevation != alive.Elevation && !escortSurvivor || alive.Elevation is < 0 or > 2 || (source.Header.Flags & HexNavigation.Hidden) != 0
                || alive.HitPoints < 1 || alive.HitPoints > DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints)
                throw new InvalidDataException("Checkpoint survivor does not match an encounter critter of its MAP.");
            HexNavigation navigation = area.Doors.Navigation(alive.Elevation);
            // A strolling townsperson may stop on an exit grid (CE's critters walk over them; only the dude uses them).
            if (navigation.IsExit(alive.Hex) && !AmbientWalker(alive.Map, source) && !VillageWalker(alive.Map, source) || navigation.BlockersAt(alive.Hex).Any(b => b.FidType != 1 && !b.IsDoor && !IsRatRubble(b.Key)))
                throw new InvalidDataException("Checkpoint survivor stands on geometry no critter can stand on.");
            _survivors.Add((alive.Map, alive.Key), alive);
        }
        // The level, and so the max HP, comes from the whole restored XP; full HP is stored as null.
        if (saved.PlayerHitPoints is int hp && hp >= MaxHitPoints) throw new InvalidDataException("Checkpoint player HP is not below the level's maximum.");
        _playerDamage = saved.PlayerHitPoints is int hurt ? MaxHitPoints - hurt : 0;
        if (saved.Poison is { } poison)
        {
            var state = new PoisonState(poison.Level, poison.TicksLeft);
            if (!state.Active || !state.Valid) throw new InvalidDataException("Checkpoint poison level or timer is out of range.");
            _poison = state;
        }
        // Absent means the start time; a stored clock is past it (or it would have been left out) and before CE's year-13 end.
        if (saved.GameTime is long time && (time <= CriticalRules.GameStartTicks || time >= CriticalRules.GameEndTicks))
            throw new InvalidDataException("Checkpoint game time is out of range.");
        _gameTime = saved.GameTime ?? CriticalRules.GameStartTicks;
        RestoreToxicGoo(saved.ToxicGoo);
        if (saved.PlayerCrippled is int crippled && (crippled == 0 || (crippled & ~(int)DamageFlags.Crippled) != 0))
            throw new InvalidDataException("Checkpoint crippled limbs are malformed.");
        _playerCrippled = (DamageFlags)(saved.PlayerCrippled ?? 0);
        if (saved.Radiation is int exposure)
        {
            // KLA-001 slice 29: rads are a general stat now (sickness, RadAway), so any positive dose is accepted.
            if (exposure <= 0) throw new InvalidDataException("Checkpoint radiation is not a positive dose.");
            _radiation = exposure;
        }
        RestoreRadiationSickness(saved.RadiationSickness);
    }

    // Hostile encounter creatures: Giant Ant (PID 382), Radscorpion (PID 5), and Spore Plant (PID 16).
    // Klamath Geckos (PIDs 80/81/83) enter combat via verified scripts (WorldKlamathGeckos); Arroyo Geckos via SpawnedCritter.
    public const int GoldenGeckoPid = 0x01000053, ToughGoldenGeckoPid = 0x01000056;
    public static readonly IReadOnlySet<int> EncounterPids = new HashSet<int> { 0x0100017E, 0x01000005, SporePlantPid };
    /// <summary>PRL-02: arvillag's Spore Plants (acsporpl attacks on sight; AI packet 5). Their art has no walk animation.</summary>
    public const int SporePlantPid = 0x01000010;
    public static readonly IReadOnlySet<int> ImmobilePids = CombatantState.ImmobilePids;
    /// <summary>The radscorpion's zclscorp combat_p_proc may poison the dude on each hit (PoisonRules).</summary>
    public const int RadscorpionPid = 0x01000005;
    /// <summary>
    /// AI packets the creatures' map_enter_p_proc sets (critter_add_trait OBJECT_AI_PACKET): zclrat Rat 7, zclscorp Scorpion 8,
    /// acsporpl Spore Plant 5, zcgecko/zclgecko Gecko 26, and actemvil gives Cameron Dumar 143 (--combat-ai-report checks the bytecode).
    /// </summary>
    public static readonly IReadOnlyDictionary<int, int> ScriptPackets = new Dictionary<int, int>
    {
        [0x0100017E] = 7, [0x01000005] = 8, [SporePlantPid] = 5, [GoldenGeckoPid] = 26, [ToughGoldenGeckoPid] = 26
    };
    public const int CameronPacket = 143;
    /// <summary>
    /// The packet a critter fights with (CE combat.aiPacket): what its script's map_enter_p_proc sets, else the value its
    /// map record stores (critterDataRead), else the PRO default (objectDataReset). --combat-ai-report checks every critter
    /// on the campaign maps stores an ai.txt packet.
    /// </summary>
    private AiPacket? CritterPacket(MapObject source, AiPacket? scripted) => scripted
        ?? Packet(ScriptPackets.TryGetValue(source.Header.Pid, out int set) ? set
            : source.State.TryGetValue("aiPacket", out int stored) ? stored
            : Current.Map.Prototypes.FirstOrDefault(p => p.Pid == source.Header.Pid) is { } proto ? CritterPrototypeData.Read(proto).AiPacket : -1);
    private AiPacket? Packet(int number) => number >= 0 && _aiPackets?.TryGetValue(number, out AiPacket? packet) == true ? packet
        : _aiPackets == null || number < 0 ? null : throw new InvalidDataException($"ai.txt has no packet {number}.");

    /// <summary>
    /// Hostile encounter critters that see the player (<see cref="CritterSight.Sees"/>, the obj_can_see_obj test their
    /// critter_p_proc makes before attacking), nearest first. CE starts the fight even when the critter has no way to the
    /// player; here a critter must also reach a hex beside the player, because leaving combat out of sight is not modelled
    /// and such a fight could never end.
    /// </summary>
    public CombatEncounter? FindEncounter(ActorLocation player)
    {
        if (player.Map != CurrentMap) return null;
        ObjectLayer? layer = Current.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == player.Elevation);
        if (layer == null) return null;

        // Pre-filter to ONLY living, visible hostile critters that actually pass CritterSight.WithinPerception BEFORE
        // paying for a full 40,000-hex CaptureCombatCoverNavigation rebuild on every single player step!
        var candidates = new List<(MapObject Foe, Prototype Proto, CritterPrototypeData Data, int Dist)>();
        foreach (MapObject raw in layer.Objects)
        {
            if (raw.Header.Pid >> 24 != 1 || IsDefeated(CurrentMap, raw.Key)) continue;
            MapObject foe = EffectiveObject(CurrentMap, raw);
            if (!HexNavigation.Valid(foe.Header.Tile) || (foe.Header.Flags & HexNavigation.Hidden) != 0
                || foe.State.GetValueOrDefault("team", 1) == 0 || !HostileCritter(CurrentMap, foe)) continue;
            int dist = FalloutGrid.Distance(player.Hex, foe.Header.Tile);
            if (dist > 52) continue;
            Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == foe.Header.Pid);
            if (prototype == null) continue;
            CritterPrototypeData protoData = CritterPrototypeData.Read(prototype);
            bool immobile = CombatantState.IsImmobile(foe.Header.Pid, foe.Header.Fid) || CombatantState.IsImmobile(protoData.Pid, protoData.Fid);
            if (immobile)
            {
                if (dist > ((protoData.Flags & CombatantState.LongLimbs) != 0 ? 2 : 1)) continue;
            }
            if (!CritterSight.WithinPerception(foe.Header.Tile, foe.Header.Rotation,
                (foe.Header.Flags & HexNavigation.Multihex) != 0, CritterSight.Perception(protoData), player.Hex, false, Sneak))
                continue;
            candidates.Add((foe, prototype, protoData, dist));
        }
        if (candidates.Count == 0) return null;

        candidates.Sort((a, b) =>
        {
            int c = a.Dist.CompareTo(b.Dist);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.Foe.Key, b.Foe.Key);
        });

        var (navigation, sightWalls) = CaptureCombatCoverNavigation(player.Elevation);
        var noticing = new List<string>();
        // Survivors of a fight the player left look out from where they stand, facing where they last turned.
        foreach (var (foe, _, protoData, dist) in candidates)
        {
            if (!CritterSight.Sees(foe, CritterSight.Perception(protoData), player.Hex, navigation, Sneak, sightWalls)) continue;
            // A creature that cannot walk starts the fight only with the player inside its reach (it could never close in).
            if (CombatantState.IsImmobile(foe.Header.Pid, foe.Header.Fid) || CombatantState.IsImmobile(protoData.Pid, protoData.Fid))
            {
                if (dist <= ((protoData.Flags & CombatantState.LongLimbs) != 0 ? 2 : 1)) noticing.Add(foe.Key);
                continue;
            }
            var probe = new[]
            {
                new CombatantState("player", "player", null, 0, true, player.Hex, player.Elevation, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 1),
                new CombatantState(foe.Key, foe.Key, foe.Header.Pid, 1, false, foe.Header.Tile, player.Elevation, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 1)
            };
            if (new CombatMovement(navigation, probe).Path(probe[0], h => FalloutGrid.Distance(h, foe.Header.Tile) <= 1) != null) noticing.Add(foe.Key);
        }
        if (noticing.Count == 0) return null;
        var passive = PassiveCritters(CurrentMap, player.Elevation, noticing).ToHashSet(StringComparer.Ordinal);
        return new CombatEncounter(player, noticing.Concat(passive.OrderBy(k => k, StringComparer.Ordinal)).ToArray(), noticing[0], passive, passive);
    }

    /// <summary>
    /// Encounter for player-initiated combat (clicking the bottom HUD attack panel outside combat): includes all living
    /// encounter critters on the current elevation with the player acting first; critters that do not currently see the
    /// player start unaware until the player enters their perception or attacks.
    /// </summary>
    public CombatEncounter? FindManualEncounter(ActorLocation player)
    {
        if (player.Map != CurrentMap) return null;
        ObjectLayer? layer = Current.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == player.Elevation);
        if (layer == null) return null;
        var (navigation, sightWalls) = CaptureCombatCoverNavigation(player.Elevation);
        var foes = new List<string>();
        var unaware = new HashSet<string>(StringComparer.Ordinal);
        foreach (MapObject foe in layer.Objects.Select(o => EffectiveObject(CurrentMap, o)).Where(o => HostileCritter(CurrentMap, o) && HexNavigation.Valid(o.Header.Tile)
                     && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, o.Key) && o.State.GetValueOrDefault("team", 1) != 0)
                     .OrderBy(o => FalloutGrid.Distance(player.Hex, o.Header.Tile)).ThenBy(o => o.Key, StringComparer.Ordinal))
        {
            Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == foe.Header.Pid);
            if (prototype == null) continue;
            bool sees = CritterSight.Sees(foe, CritterSight.Perception(CritterPrototypeData.Read(prototype)), player.Hex, navigation, Sneak, sightWalls);
            foes.Add(foe.Key);
            if (!sees) unaware.Add(foe.Key);
        }
        var passive = PassiveCritters(CurrentMap, player.Elevation, foes).ToHashSet(StringComparer.Ordinal);
        foreach (string key in passive.OrderBy(k => k, StringComparer.Ordinal)) { foes.Add(key); unaware.Add(key); }
        return foes.Count == 0 ? null : new CombatEncounter(player, foes.ToArray(), "player", unaware, passive);
    }

    /// <summary>
    /// Detonates a placed explosive at <paramref name="center"/> outside combat (CE _queue_do_explosion / _action_explode):
    /// damages or kills any living encounter critters on that map and elevation within <paramref name="radius"/> hexes, and
    /// damages the player when standing within the blast radius. Script critters (Arroyo's villagers, argarden's geckos) are
    /// hit alike; their deaths run destroy_p_proc. Their damage_p_proc does nothing here: CE's explosion attack has the
    /// explosion object as attacker (source_obj), never dude_obj, which is what those procs test.
    /// <para>Then CE's _report_explosion with the dude as source (_queue_do_explosion_ passes gDude): the kills give him their
    /// experience (none when the blast killed him), each survivor gets him as its danger and, through reactionSetValue, a
    /// verified script's LVAR 0 (the reaction its talk_p_proc reads) becomes -3; <see cref="ExplosionEncounter"/> is the fight
    /// it requests.</para>
    /// </summary>
    public ExplosionTriggered ApplyExplosion(ActorLocation center, int radius, int minDamage, int maxDamage, int bonusDamage, ICombatRandom random, out bool playerDied)
    {
        ArgumentNullException.ThrowIfNull(center);
        ArgumentNullException.ThrowIfNull(random);
        playerDied = false;
        var hits = new List<ExplosionHit>();
        var killed = new List<(MapObject Critter, Prototype Prototype)>();
        var struck = new List<MapObject>();
        CombatWeapon blast = CombatWeapon.Unarmed(DamageType.Explosion);
        if (_areas.TryGetValue(center.Map, out WorldArea? area) && area.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == center.Elevation) is { } layer)
        {
            foreach (MapObject foe in layer.Objects.Select(o => EffectiveObject(center.Map, o)).Where(o => (EncounterPids.Contains(o.Header.Pid) || ScriptCombatant(center.Map, o))
                         && HexNavigation.Valid(o.Header.Tile) && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(center.Map, o.Key)
                         && FalloutGrid.Distance(center.Hex, o.Header.Tile) <= radius)
                         .OrderBy(o => FalloutGrid.Distance(center.Hex, o.Header.Tile)).ThenBy(o => o.Key, StringComparer.Ordinal))
            {
                Prototype? prototype = area.Map.Prototypes.FirstOrDefault(p => p.Pid == foe.Header.Pid);
                if (prototype == null) continue;
                var stats = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype));
                int currentHp = foe.State.TryGetValue("hp", out int stored) ? stored : stats.MaxHitPoints;
                DamageFlags crippled = _survivors.TryGetValue((center.Map, foe.Key), out SurvivingCritter? before) ? before.Crippled : DamageFlags.None;
                int roll = random.Between(minDamage, maxDamage) + bonusDamage;
                int damage = DamageCalculator.Apply(roll, blast, stats.Threshold(DamageType.Explosion), stats.Resistance(DamageType.Explosion));
                int hp = Math.Max(0, currentHp - damage);
                hits.Add(new ExplosionHit(foe.Key, roll, damage, hp));
                if (hp <= 0)
                {
                    _survivors.Remove((center.Map, foe.Key));
                    if (center.Map == CurrentMap) _wanderTimers.Remove(foe.Key);
                    killed.Add((foe, prototype));
                }
                else
                {
                    struck.Add(foe);
                    if (damage > 0)
                        _survivors[(center.Map, foe.Key)] = new SurvivingCritter(center.Map, foe.Key, foe.Header.Pid, center.Elevation, foe.Header.Tile, hp, foe.Header.Rotation, crippled);
                }
            }
        }
        if (CurrentMap == center.Map && Location.Elevation == center.Elevation && FalloutGrid.Distance(center.Hex, Location.Hex) <= radius)
        {
            var stats = PlayerStats();
            int roll = random.Between(minDamage, maxDamage) + bonusDamage;
            int damage = DamageCalculator.Apply(roll, blast, stats.Threshold(DamageType.Explosion), stats.Resistance(DamageType.Explosion));
            int after = Math.Max(0, HitPoints - damage);
            hits.Add(new ExplosionHit("player", roll, damage, after));
            if (damage >= HitPoints) playerDied = true;
            else _playerDamage += damage;
        }
        // _combat_give_exps returns for a dead dude: those corpses then give nothing (kept as Trapped, which awards no XP).
        int experience = 0;
        foreach (var (critter, prototype) in killed)
        {
            _defeated[(center.Map, critter.Key)] = new DefeatedCritter(center.Map, critter.Key, critter.Header.Pid, center.Elevation, critter.Header.Tile, Trapped: playerDied);
            if (!playerDied && !PartyCritter(center.Map, critter)) experience += CritterPrototypeData.Read(prototype).Experience;
        }
        if (experience > 0) { _combatExperience += experience; GainExperience(experience); }
        RunDeathScripts(killed.Select(k => (center.Map, k.Critter.Key)), _ => false);
        foreach (MapObject survivor in struck) ReactToDude(center.Map, survivor);
        _explosionStruck = (center.Map, center.Elevation, struck.Select(s => s.Key).ToArray());
        return new ExplosionTriggered(center.Hex, radius, hits.ToArray());
    }

    // The survivors of the last out-of-combat blast, in hit order (the first one is CE's anyDefender).
    private (int Map, int Elevation, string[] Keys)? _explosionStruck;

    /// <summary>reactionSetValue(critter, -3): a verified script's LVAR 0, which its talk_p_proc reads as the reaction.</summary>
    private void ReactToDude(int map, MapObject critter)
    {
        if (HostilityRule(map, critter) == null || LocalBlock(map, critter.Header.Sid)?.ToArray() is not { Length: > 0 } locals) return;
        locals[0] = -3;
        _scriptLocals[(map, critter.Header.Sid)] = locals;
    }

    /// <summary>
    /// The fight CE's _report_explosion requests after the last <see cref="ApplyExplosion"/> outside combat: the first living
    /// critter the blast hit attacks the dude (CombatStartData attacker = anyDefender, defender = dude), with every other
    /// struck survivor holding him as its danger, the hostile critters that see him as <see cref="FindEncounter"/> finds them,
    /// and the rest of the elevation's script critters passive. Null when nobody survived the blast on the dude's elevation
    /// (CE's _combat starts only with the attacker on the current elevation) or a fight is already open. It is asked once.
    /// </summary>
    public CombatEncounter? ExplosionEncounter()
    {
        var struck = _explosionStruck;
        _explosionStruck = null;
        if (InCombat || struck is not { } s || s.Map != CurrentMap || s.Elevation != Location.Elevation) return null;
        string[] alive = s.Keys.Where(k => !IsDefeated(CurrentMap, k)).ToArray();
        if (alive.Length == 0) return null;
        CombatEncounter? sighted = FindEncounter(Location);
        var foes = alive.Concat(sighted?.FoeKeys.Where(k => sighted.PassiveKeys?.Contains(k) != true) ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.Ordinal).ToList();
        var passive = PassiveCritters(CurrentMap, Location.Elevation, foes).ToHashSet(StringComparer.Ordinal);
        return new CombatEncounter(Location, foes.Concat(passive.OrderBy(k => k, StringComparer.Ordinal)).ToArray(), alive[0], passive, passive);
    }

    /// <summary>Opens the fight for an encounter found at the actor's current location; the noticing critter acts first (CE).</summary>
    public CombatSession BeginCombat(CombatEncounter encounter, CombatWeapon playerWeapon, ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(encounter); ArgumentNullException.ThrowIfNull(playerWeapon);
        if (encounter.Player != Location) throw new InvalidOperationException("The encounter belongs to another actor location.");
        if (InCombat || _activeFight != null && _companionEquipment.Count != 0)
            throw new InvalidOperationException("The previous fight is still open or its outcome has not been committed.");
        var roots = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
        _fightItems.Clear();
        // A script's requested attack (attack_complex) is the fight now opening.
        _scriptAttackers.RemoveWhere(a => a.Map == CurrentMap && encounter.FoeKeys.Contains(a.Key));
        var stats = PlayerStats();
        var combatants = new List<CombatantState> { new("player", Character.Name, null, 0, true, Location.Hex, Location.Elevation, stats,
            playerWeapon, HitPoints, healingDoses: HealingDoses) { Rotation = Location.Rotation, PoisonResistance = Sheet.PoisonResistance, Poison = _poison, Conditions = _playerCrippled,
            AlternateWeapon = HandWeapon(Other(ActiveHand)), RightHandActive = ActiveHand == Hand.Right, Ammunition = CarriedAmmunition() } };
        var hexes = new HashSet<int> { Location.Hex };
        foreach (string key in encounter.FoeKeys)
        {
            if (!roots.TryGetValue(key, out MapObject? source) || IsDefeated(CurrentMap, key) || _companionEquipment.ContainsKey((CurrentMap, key)))
                throw new InvalidOperationException("Encounter critter is no longer available.");
            Prototype prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == source.Header.Pid)
                ?? throw new System.IO.InvalidDataException($"Critter prototype {source.Header.Pid:X8} is not part of the map dependencies.");
            var arms = CritterArms(CurrentMap, source);
            MapObject effective = EffectiveObject(CurrentMap, source);
            // A critter CE placed on an occupied hex (the critter_attempt_placement fallback) stays out of this fight.
            if (!hexes.Add(effective.Header.Tile)) continue;
            var scripted = ScriptCombatSource(CurrentMap, effective);
            CombatantState foe = CombatantState.FromMapCritter(scripted?.Source ?? effective, CritterPrototypeData.Read(prototype), $"PID {source.Header.Pid:X8}",
                arms?.Weapon, source.Header.Pid == RadscorpionPid, CritterPacket(scripted?.Source ?? effective, scripted?.Packet),
                arms?.Second, arms?.Ammunition);
            BeginCritterConditions(CurrentMap, effective, foe);
            EquipCarriedWeapons(foe, CurrentMap, source, effective.Header.Fid);
            EquipCarriedDrugs(foe, CurrentMap, source);
            KeepCritterHand(foe, CurrentMap, effective);
            foe.Immobile = foe.Immobile || CombatantState.IsImmobile(source.Header.Pid, prototype.Fid);
            foe.Passive = encounter.PassiveKeys?.Contains(key) == true;
            if (!foe.Passive && encounter.UnawareKeys?.Contains(key) != true) MarkScriptAttack(CurrentMap, effective);
            combatants.Add(foe);
        }
        if (SmileyCombatant(hexes) is { } escort) combatants.Add(escort);
        if (YellowCombatant(hexes) is { } yellow) combatants.Add(yellow);
        // CMP-001: the party fights beside the dude, played by hand.
        combatants.AddRange(PartyCombatants(hexes));
        int combatMap = CurrentMap, combatElevation = Location.Elevation;
        var (navigation, walls) = CaptureCombatCoverNavigation(combatElevation);
        var session = new CombatSession(combatants, navigation, random, encounter.InitiatorKey, _gameTime,
            cover: CoverForCombat(), unawareFoes: encounter.UnawareKeys, isHazard: hex => IsArmedTrap(combatMap, combatElevation, hex),
            smartEndRules: AutoEndCombat, joinPerceivingHostiles: TryJoinNearbyEncounterCritters, compound: walls,
            onTurn: PrologueWorldMap.KlamathMaps.Contains(combatMap) ? RunKlamathCombatTurn : null);
        session.TacticalApproach = DirectionalCoverEnabled;
        session.Taunts = CombatTauntsForFight();
        session.PlayerAddicted = PlayerAddictedTo;
        session.GroundItems = FightGroundItems;
        _activeFight = session; _activeFightMap = CurrentMap; _fightLogCursor = 0; session.Thrown = OnThrown; session.WeaponLost = OnWeaponLost; session.Bystander = (tile, elevation) => FightBystander(session, tile, elevation); BeginFightRadiationDrugs(session, combatants[0]);
        BeginKlamathGeckoCombat(session, Current.Map);
        if (PrologueWorldMap.KlamathMaps.Contains(combatMap)) session.WantToJoin = critter => { RunSmileyCombatTurn(critter); JoinYellowAtRound(critter); };
        BeginArgardenGeckoCombat(session);
        session.SetPlayerDrugState(Sheet.EffectiveUnclamped, _drugEvents);
        if (LiveWorldRandom != null) session.WorldElapsed = AdvanceWorldDuringCombat;
        session.ThrownObstacleClassifier = blocker => ClassifyThrownObstacle(combatMap, blocker); _fightLoads = new(_loads);
        BeginFightTraps(session, random); BeginFightSneak(session);
        return session;
    }

    // _combatai_msg reads combatai.msg (combat_taunts on, CE's default). Its dice are seeded by the clock apart from the
    // fight's, so a fight's rolls are the same with or without taunts.
    private CombatTaunts? CombatTauntsForFight() => ScriptProfile() is { } profile
        ? new CombatTaunts(id => profile.GameMessage("combatai", id), new SeededCombatRandom((ulong)_gameTime ^ 0xC0AB_A1A1UL))
        : null;

    internal ThrownImpactKind ClassifyThrownObstacle(int mapId, HexBlocker blocker)
    {
        if (blocker.IsDoor) return ThrownImpactKind.ThinMetalWall;
        if (_areas.TryGetValue(mapId, out WorldArea? area))
        {
            MapObject? obj = area.Map.ObjectLayers.SelectMany(l => l.Objects).FirstOrDefault(o => o.Key == blocker.Key);
            if (obj != null)
            {
                if (obj.Header.Pid is 0x02000640 or 0x02000641) return ThrownImpactKind.ThinMetalWall;
                if (obj.Header.Pid == 0x020003A4) return ThrownImpactKind.ThickStoneWall;
                if ((obj.Header.Pid >> 24) == 2 && obj.Subtype == 0) return ThrownImpactKind.ThinMetalWall;
            }
        }
        if (blocker.Key.Contains("door", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("arch", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("pipe", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("metal", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("grate", StringComparison.OrdinalIgnoreCase)
            || blocker.Key.Contains("fence", StringComparison.OrdinalIgnoreCase))
            return ThrownImpactKind.ThinMetalWall;
        return blocker.FidType == 3 ? ThrownImpactKind.ThickStoneWall : ThrownImpactKind.SceneryObstacle;
    }

    /// <summary>A map critter built for a fight already running (its arms, drugs, conditions, script team and packet).</summary>
    private CombatantState Newcomer(MapObject foe, Prototype prototype, CritterPrototypeData protoData)
    {
        var arms = CritterArms(CurrentMap, foe);
        var scripted = ScriptCombatSource(CurrentMap, foe);
        CombatantState newcomer = CombatantState.FromMapCritter(scripted?.Source ?? foe, protoData, $"PID {foe.Header.Pid:X8}",
            arms?.Weapon, foe.Header.Pid == RadscorpionPid, CritterPacket(scripted?.Source ?? foe, scripted?.Packet),
            arms?.Second, arms?.Ammunition);
        BeginCritterConditions(CurrentMap, foe, newcomer);
        EquipCarriedWeapons(newcomer, CurrentMap, foe, foe.Header.Fid);
        EquipCarriedDrugs(newcomer, CurrentMap, foe);
        KeepCritterHand(newcomer, CurrentMap, foe);
        newcomer.Immobile = newcomer.Immobile || CombatantState.IsImmobile(foe.Header.Pid, prototype.Fid);
        return newcomer;
    }

    /// <summary>
    /// <see cref="CombatSession.Bystander"/>: the living, visible critter of this map on that hex, outside the fight, built
    /// as a newcomer (companions and escorts away from their own fight rules stay out).
    /// </summary>
    private CombatantState? FightBystander(CombatSession session, int tile, int elevation)
    {
        if (!ReferenceEquals(session, _activeFight) || CurrentMap != _activeFightMap) return null;
        if (Current.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == elevation) is not { } layer) return null;
        var inFight = session.Combatants.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        MapObject? critter = layer.Objects.Select(o => EffectiveObject(CurrentMap, o)).FirstOrDefault(o => o.Header.Pid >> 24 == 1
            && o.Header.Tile == tile && o.Header.Elevation == elevation && !inFight.Contains(o.Key) && (o.Header.Flags & HexNavigation.Hidden) == 0
            && !IsDefeated(CurrentMap, o.Key) && !_companionEquipment.ContainsKey((CurrentMap, o.Key)) && !SulikAwayFromHome(CurrentMap, o.Key)
            && CompanionActor(CurrentMap, o.Key) == null);
        if (critter == null || Current.Map.Prototypes.FirstOrDefault(p => p.Pid == critter.Header.Pid) is not { } prototype) return null;
        return Newcomer(critter, prototype, CritterPrototypeData.Read(prototype));
    }

    private void TryJoinNearbyEncounterCritters(CombatSession session)
    {
        if (session.Turn.Over || !ReferenceEquals(session, _activeFight) || CurrentMap != _activeFightMap) return;
        ProcessFightDamage(session);
        if (session.Combatants.FirstOrDefault(c => c.IsPlayer && c.Alive) is not { } playerCombatant) return;
        ObjectLayer? layer = Current.Map.ObjectLayers.FirstOrDefault(l => l.Elevation == playerCombatant.Elevation);
        if (layer == null) return;
        HexNavigation navigation = Current.Doors.Navigation(playerCombatant.Elevation);
        var existing = session.Combatants.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var occupied = session.Combatants.Where(c => c.Alive).Select(c => c.Hex).ToHashSet();

        foreach (MapObject foe in layer.Objects.Select(o => EffectiveObject(CurrentMap, o))
                     .Where(o => HostileCritter(CurrentMap, o) && !existing.Contains(o.Key) && HexNavigation.Valid(o.Header.Tile)
                         && (o.Header.Flags & HexNavigation.Hidden) == 0 && !IsDefeated(CurrentMap, o.Key)
                         && o.State.GetValueOrDefault("team", 1) != 0 && !occupied.Contains(o.Header.Tile))
                     .OrderBy(o => FalloutGrid.Distance(playerCombatant.Hex, o.Header.Tile)).ThenBy(o => o.Key, StringComparer.Ordinal))
        {
            Prototype? prototype = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == foe.Header.Pid);
            if (prototype == null) continue;
            CritterPrototypeData protoData = CritterPrototypeData.Read(prototype);
            if (!CritterSight.Sees(foe, CritterSight.Perception(protoData), playerCombatant.Hex, navigation, session.PlayerSneak, session.SightWalls)) continue;
            CombatantState newcomer = Newcomer(foe, prototype, protoData);
            if (newcomer.Immobile && FalloutGrid.Distance(newcomer.Hex, playerCombatant.Hex) > Math.Max(1, CombatSession.Range(newcomer))) continue;
            if (session.Movement.Path(newcomer, h => FalloutGrid.Distance(h, playerCombatant.Hex) <= Math.Max(1, CombatSession.Range(newcomer))) == null) continue;
            if (session.TryJoinCombatant(newcomer)) { occupied.Add(newcomer.Hex); MarkScriptAttack(CurrentMap, foe); }
        }
    }
}
