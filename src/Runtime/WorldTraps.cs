using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// A spear trap's state (optional, v13-v14): Noticed is the spatial script's L0 (an armed plate lies there), Sprung its
/// spear having flown (L1, or set off from the plate), Disarmed the plate script's success; either of the last two is the
/// trap's map variable, which keeps it from firing again.
/// </summary>
public sealed record SavedTrap([property: JsonRequired] int Map, [property: JsonRequired] int Sid, bool Noticed = false, bool Sprung = false, bool Disarmed = false);

public enum TrapEventKind { Noticed, Dodged, Hit, Disarmed, DisarmFailed, SetOff, Avoided }
/// <summary>
/// What a trap did: the message (sprtrp0.msg / generic.msg), the damage of a hit and where its spear lands (PID 320, not
/// placed as an item here); Experience is the disarm's. Critical: an RPU notice's critical success (message 100/101).
/// Avoided: the RPU's Light Step kept the spear in the wall.
/// </summary>
public sealed record TrapEvent(TrapEventKind Kind, int Sid, int Damage = 0, int? SpearLanding = null, int Experience = 0, bool Critical = false);
/// <summary>The critter whose step runs a trap: its PE, AG and LK, and whether it is the dude with Light Step.</summary>
public readonly record struct TrapMover(int Perception, int Agility, int Luck, bool LightStep)
{
    public static TrapMover Of(Special special, bool lightStep = false) => new(special.Perception, special.Agility, special.Luck, lightStep);
}
/// <summary>Stop: a noticed trap ends the walk (reg_anim_func ANIM_CLEAR). Lethal: the spear would kill; nothing was applied.</summary>
public sealed record TrapResult(TrapEvent[] Events, bool Stop, bool Lethal);
public enum TrapPlate { Hidden, Armed, Disarmed, Sprung }
public enum TrapUseStatus { Ready, NoTrap, Inactive, TooFar, InCombat, Busy }

public sealed partial class WorldSession
{
    private readonly Dictionary<(int Map, int Sid), SavedTrap> _trapStates = new();
    private readonly Dictionary<int, TempleTrapProfile> _trapProfiles = new();

    // The traps of a map: none without a trap profile.
    private IReadOnlyList<TempleTrap> TrapsOf(int map)
    {
        if (_trapProfile == null || !_areas.TryGetValue(map, out WorldArea? area)) return Array.Empty<TempleTrap>();
        if (!_trapProfiles.TryGetValue(map, out TempleTrapProfile? profile)) _trapProfiles[map] = profile = _trapProfile(area.Map);
        return profile.Traps;
    }
    private SavedTrap TrapState(int map, TempleTrap trap) => _trapStates.GetValueOrDefault((map, trap.Sid)) ?? new SavedTrap(map, trap.Sid);
    private static bool Inactive(SavedTrap state) => state.Sprung || state.Disarmed;

    internal IEnumerable<int> ArmedTrapHexes(int map, int elevation)
    {
        Dictionary<(int Map, int Sid), SavedTrap> states = _fightTraps != null && map == _activeFightMap ? _fightTraps : _trapStates;
        foreach (TempleTrap trap in TrapsOf(map))
            if (trap.Elevation == elevation && Plate(states.GetValueOrDefault((map, trap.Sid)) ?? new SavedTrap(map, trap.Sid)) == TrapPlate.Armed)
                yield return trap.Tile;
    }

    internal bool IsArmedTrap(int map, int elevation, int hex)
    {
        Dictionary<(int Map, int Sid), SavedTrap> states = _fightTraps != null && map == _activeFightMap ? _fightTraps : _trapStates;
        foreach (TempleTrap trap in TrapsOf(map))
            if (trap.Elevation == elevation && trap.Tile == hex
                && Plate(states.GetValueOrDefault((map, trap.Sid)) ?? new SavedTrap(map, trap.Sid)) == TrapPlate.Armed)
                return true;
        return false;
    }

    /// <summary>The current map's traps with what lies on their tile.</summary>
    public IReadOnlyList<(TempleTrap Trap, TrapPlate Plate)> Traps => TrapsOf(CurrentMap)
        .Select(t => (t, Plate((_fightTraps ?? _trapStates).GetValueOrDefault((CurrentMap, t.Sid)) ?? new SavedTrap(CurrentMap, t.Sid)))).ToArray();
    private static TrapPlate Plate(SavedTrap state) => state.Sprung ? TrapPlate.Sprung : state.Disarmed ? TrapPlate.Disarmed : state.Noticed ? TrapPlate.Armed : TrapPlate.Hidden;

    /// <summary>The XP of the traps the player disarmed (25 each, once).</summary>
    public int TrapExperience => _trapStates.Values.Count(s => s.Disarmed) * TempleTrapProfile.DisarmExperience;

    /// <summary>
    /// The spatial scripts of the player's new hex, outside a fight (CE scriptsExecSpatialProc after each step): each trap of
    /// the elevation whose tile it is, or within whose radius it lies, runs spatial_p_proc with the dude as its source.
    /// </summary>
    public TrapResult EnterTrapHex(ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (InCombat) return new(Array.Empty<TrapEvent>(), false, false);
        var states = new Dictionary<(int Map, int Sid), SavedTrap>(_trapStates);
        var (events, stop, damage, _) = Spatial(states, CurrentMap, Location.Elevation, Location.Hex, PlayerMover, random);
        if (damage > 0 && damage >= HitPoints) return new(events, stop, true);
        Adopt(states);
        _playerDamage += damage;
        return new(events, stop, false);
    }

    // spatial_p_proc of every trap reaching a mover's new hex, with that critter as source_obj, on the given states.
    // A notice stops the mover (reg_anim_func ANIM_CLEAR); it is found whenever the dude does not run, and the dude never
    // runs here. The caller applies any spear damage. A failed perception check can roll without generating an event.
    private (TrapEvent[] Events, bool Stop, int Damage, bool Rolled) Spatial(Dictionary<(int Map, int Sid), SavedTrap> states, int map, int elevation, int hex,
        TrapMover mover, ICombatRandom random)
    {
        var events = new List<TrapEvent>(); bool stop = false, rolled = false; int damage = 0;
        foreach (TempleTrap trap in TrapsOf(map).Where(t => t.Elevation == elevation))
        {
            int distance = FalloutGrid.Distance(trap.Tile, hex);
            if (trap.Tile != hex && (trap.Radius == 0 || distance > trap.Radius)) continue;
            SavedTrap state = states.GetValueOrDefault((map, trap.Sid)) ?? new SavedTrap(map, trap.Sid);
            var (next, stepEvents, halted, hurt, attempted) = TrapStep(trap, state, distance, hex, mover, random);
            events.AddRange(stepEvents); stop |= halted; damage += hurt; rolled |= attempted; state = next;
            states[(map, trap.Sid)] = state;
        }
        return (events.ToArray(), stop, damage, rolled);
    }

    private TrapMover PlayerMover => TrapMover.Of(PlayerStats().Special, _perks.Rank(Perk.LightStep) > 0);

    /// <summary>One trap's spatial_p_proc for a mover at a distance from it: its new state, what happened, whether the walk
    /// stops, the spear's damage and whether the step consumed random rolls.</summary>
    internal static (SavedTrap State, TrapEvent[] Events, bool Stop, int Damage, bool Rolled) TrapStep(TempleTrap trap, SavedTrap state, int distance, int hex,
        TrapMover mover, ICombatRandom random)
    {
        var events = new List<TrapEvent>(); bool stop = false; int damage = 0, perception = mover.Perception;
        // do_check(PE, min(0, PE - 2 x distance)): a d10 against the stat with the modifier (statRoll, no criticals). The
        // RPU's roll_vs_stat draws a d100 first, critical on d100 + (LK - 5) above 95.
        bool rolled = distance <= perception && !state.Noticed && !state.Sprung;
        if (rolled)
        {
            int critical = trap.Rules == TrapRules.Rpu ? random.Between(1, 100) : 0;
            if (random.Between(1, 10) <= perception + Math.Min(0, perception - 2 * distance))
            {
                events.Add(new(TrapEventKind.Noticed, trap.Sid, Critical: trap.Rules == TrapRules.Rpu && critical + mover.Luck - 5 > 95));
                state = state with { Noticed = true }; stop = true;
            }
        }
        if (distance == 0 && !Inactive(state))
        {
            rolled = true;
            // RPU: source == dude && has_trait(perk Light Step) && random(0, 1) == 1, every operand evaluated.
            bool avoided = trap.Rules == TrapRules.Rpu && random.Between(0, 1) == 1 && mover.LightStep;
            TrapEvent shot = avoided ? new(TrapEventKind.Avoided, trap.Sid) : CheckHit(trap, hex, mover.Agility, random);
            events.Add(shot); damage += shot.Damage;
            state = state with { Sprung = true };
        }
        return (state, events.ToArray(), stop, damage, rolled);
    }

    private void Adopt(Dictionary<(int Map, int Sid), SavedTrap> states)
    {
        _trapStates.Clear();
        foreach (var pair in states) _trapStates[pair.Key] = pair.Value;
    }

    // The open fight's copy: its movers' steps write into it until the fight is applied or dropped.
    private Dictionary<(int Map, int Sid), SavedTrap>? _fightTraps;

    // CombatSession.Entered: animated steps run the spatial scripts on their destination hex.
    private (bool Stop, int Damage, CombatEvent[] Events, bool Rolled) OnCombatStep(CombatSession fight, CombatantState mover, int hex)
    {
        if (_fightTraps == null) return (false, 0, Array.Empty<CombatEvent>(), false);
        var (events, stop, damage, rolled) = Spatial(_fightTraps, CurrentMap, mover.Elevation, hex, mover.IsPlayer ? PlayerMover : TrapMover.Of(mover.Stats.Special), _fightRandom!);
        var spatialEvents = events.Select(e => (CombatEvent)new TrapTriggered(mover.Id, e.Sid, e.Kind, e.Damage, e.SpearLanding));
        if (_fightGoo is { } effects && mover.IsPlayer)
        {
            ToxicGooEvent[] goo = GooStep(effects, mover.Elevation, hex, mover.Stats, WornArmor()?.Pid, fight.GameTime, _fightRandom!);
            damage += goo.Sum(e => e.Damage);
            spatialEvents = spatialEvents.Concat(goo.Select(e => new ToxicGooTriggered(mover.Id, e)));
        }
        return (stop, damage, spatialEvents.ToArray(), rolled);
    }
    private ICombatRandom? _fightRandom;

    private void BeginFightTraps(CombatSession session, ICombatRandom random)
    {
        _fightTraps = new(_trapStates); _fightRandom = random;
        _fightGoo = ToxicGooSpatials.Count == 0 ? null : new GooEffects(_goo);
        session.Entered = (mover, hex) => OnCombatStep(session, mover, hex);
    }
    private void CommitFightTraps(Dictionary<(int Map, int Sid), SavedTrap>? fightTraps) { if (fightTraps != null) Adopt(fightTraps); }
    private void DropFightTraps() { _fightTraps = null; _fightRandom = null; _fightGoo = null; }

    /// <summary>A wanderer's walk outside a fight (WorldWander) runs the traps of each hex it enters; it ends where a trap is
    /// noticed or a spear kills it.</summary>
    private (int Stop, int Damage, TrapEvent[] Events) WanderTraps(int[] steps, int elevation, CritterPrototypeData critter, int hitPoints, ICombatRandom random)
    {
        TrapMover mover = TrapMover.Of(DerivedCombatStats.FromCritter(critter).Special);
        var states = new Dictionary<(int Map, int Sid), SavedTrap>(_trapStates); var events = new List<TrapEvent>(); int damage = 0;
        for (int i = 0; i < steps.Length; i++)
        {
            var (step, stop, hurt, _) = Spatial(states, CurrentMap, elevation, steps[i], mover, random);
            events.AddRange(step); damage += hurt;
            if (stop || damage >= hitPoints) { Adopt(states); return (i, damage, events.ToArray()); }
        }
        Adopt(states);
        return (steps.Length - 1, damage, events.ToArray());
    }

    /// <summary>What the traps did to wandering creatures during the last AdvanceTime (the key is the critter's).</summary>
    public IReadOnlyList<(string Key, TrapEvent Event)> WanderTrapEvents => _wanderTrapEvents;
    private readonly List<(string Key, TrapEvent Event)> _wanderTrapEvents = new();

    // Check_Hit: do_check(AG, 0) dodges and the spear flies 3 hexes past; else critter_dmg(random(1, 4)) bypassing armor
    // (actionDamage then takes the amount as it is) and it lands at the victim's feet.
    private static TrapEvent CheckHit(TempleTrap trap, int hex, int agility, ICombatRandom random)
    {
        if (random.Between(1, 10) <= agility)
        {
            int rotation = OriginalStraightPath.RotationTo(trap.SpearOrigin, hex), landing = hex;
            for (int i = 0; i < TempleTrapProfile.PastHexes && FalloutGrid.Neighbor(landing, rotation) is int next; i++) landing = next;
            return new(TrapEventKind.Dodged, trap.Sid, SpearLanding: landing);
        }
        return new(TrapEventKind.Hit, trap.Sid, random.Between(TempleTrapProfile.MinDamage, TempleTrapProfile.MaxDamage), hex);
    }

    /// <summary>Using Traps on a noticed trap's armed plate from beside it (or on it), outside a fight and standing still.</summary>
    public TrapUseStatus CanDisarmTrap(int sid, bool moving)
    {
        if (InCombat) return TrapUseStatus.InCombat;
        if (moving) return TrapUseStatus.Busy;
        TempleTrap? trap = TrapsOf(CurrentMap).FirstOrDefault(t => t.Sid == sid);
        if (trap == null || !TrapState(CurrentMap, trap).Noticed || trap.Elevation != Location.Elevation) return TrapUseStatus.NoTrap;
        if (Inactive(TrapState(CurrentMap, trap))) return TrapUseStatus.Inactive;
        return FalloutGrid.Distance(trap.Tile, Location.Hex) <= 1 ? TrapUseStatus.Ready : TrapUseStatus.TooFar;
    }

    /// <summary>
    /// use_skill_on_p_proc with Traps: roll_vs_skill(dude, Traps, 0) (skillRoll: the skill against a d100, the critical die
    /// with the critical chance from day 1). Success disarms it for 25 XP; a critical failure sets it off at the dude; a
    /// failure leaves it armed.
    /// </summary>
    public TrapResult DisarmTrap(int sid, ICombatRandom random, bool moving)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (CanDisarmTrap(sid, moving) != TrapUseStatus.Ready) return new(Array.Empty<TrapEvent>(), false, false);
        TempleTrap trap = TrapsOf(CurrentMap).Single(t => t.Sid == sid);
        PlayerCharacter sheet = Sheet;
        SkillCheckResult check = PercentileSkillCheck.Roll(sheet.Skill(CharacterSkill.Traps), 0, sheet.CriticalChance,
            _gameTime / CriticalRules.TicksPerDay >= 1, () => random.Between(1, 100));
        SavedTrap state = TrapState(CurrentMap, trap);
        if (check.Outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess)
        {
            int before = Experience;
            _trapStates[(CurrentMap, sid)] = state with { Disarmed = true };
            GainExperience(TempleTrapProfile.DisarmExperience);
            return new(new[] { new TrapEvent(TrapEventKind.Disarmed, sid, Experience: Experience - before) }, false, false);
        }
        if (check.Outcome != SkillRollOutcome.CriticalFailure) return new(new[] { new TrapEvent(TrapEventKind.DisarmFailed, sid) }, false, false);
        TrapEvent shot = CheckHit(trap, Location.Hex, PlayerStats().Special.Agility, random);
        var events = new[] { new TrapEvent(TrapEventKind.SetOff, sid), shot };
        if (shot.Damage > 0 && shot.Damage >= HitPoints) return new(events, false, true);
        _trapStates[(CurrentMap, sid)] = state with { Sprung = true };
        _playerDamage += shot.Damage;
        return new(events, false, false);
    }

    private void ResetTraps() { _trapStates.Clear(); _wanderTrapEvents.Clear(); DropFightTraps(); }

    private SavedTrap[]? CaptureTraps() => _trapStates.Count == 0 ? null
        : _trapStates.Values.Where(s => s.Noticed || s.Sprung || s.Disarmed).OrderBy(s => s.Map).ThenBy(s => s.Sid).ToArray() is { Length: > 0 } rows ? rows : null;

    // After the areas: each row names a trap of a known map once, with at least one state set.
    private void RestoreTraps(SavedTrap[]? saved)
    {
        ResetTraps();
        if (saved == null) return;
        if (saved.Length == 0) throw new InvalidDataException("Checkpoint traps store their default explicitly.");
        foreach (SavedTrap row in saved)
        {
            if (row == null || !_areas.ContainsKey(row.Map) || TrapsOf(row.Map).All(t => t.Sid != row.Sid) || !(row.Noticed || row.Sprung || row.Disarmed)
                || row.Sprung && row.Disarmed || row.Disarmed && !row.Noticed || !_trapStates.TryAdd((row.Map, row.Sid), row))
                throw new InvalidDataException("Checkpoint trap is not possible.");
        }
    }
}
