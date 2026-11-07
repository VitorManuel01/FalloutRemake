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
/// A spear trap's state (optional, inside v13): Noticed is the spatial script's L0 (an armed plate lies there), Sprung its
/// spear having flown (L1, or set off from the plate), Disarmed the plate script's success; either of the last two is the
/// trap's map variable, which keeps it from firing again.
/// </summary>
public sealed record SavedTrap([property: JsonRequired] int Map, [property: JsonRequired] int Sid, bool Noticed = false, bool Sprung = false, bool Disarmed = false);

public enum TrapEventKind { Noticed, Dodged, Hit, Disarmed, DisarmFailed, SetOff }
/// <summary>
/// What a trap did: the message (sprtrp0.msg / generic.msg), the damage of a hit and where its spear lands (PID 320, not
/// placed as an item here); Experience is the disarm's.
/// </summary>
public sealed record TrapEvent(TrapEventKind Kind, int Sid, int Damage = 0, int? SpearLanding = null, int Experience = 0);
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

    /// <summary>The current map's traps with what lies on their tile.</summary>
    public IReadOnlyList<(TempleTrap Trap, TrapPlate Plate)> Traps => TrapsOf(CurrentMap).Select(t => (t, Plate(TrapState(CurrentMap, t)))).ToArray();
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
        int hex = Location.Hex, perception = PlayerStats().Special.Perception;
        var events = new List<TrapEvent>(); var changed = new Dictionary<(int, int), SavedTrap>(); bool stop = false; int damage = 0;
        foreach (TempleTrap trap in TrapsOf(CurrentMap).Where(t => t.Elevation == Location.Elevation))
        {
            int distance = FalloutGrid.Distance(trap.Tile, hex);
            if (trap.Tile != hex && (trap.Radius == 0 || distance > trap.Radius)) continue;
            SavedTrap state = TrapState(CurrentMap, trap);
            // do_check(PE, min(0, PE - 2 x distance)): a d10 against the stat with the modifier (statRoll, no criticals).
            if (distance <= perception && !state.Noticed && !state.Sprung && random.Between(1, 10) <= perception + Math.Min(0, perception - 2 * distance))
            {
                events.Add(new(TrapEventKind.Noticed, trap.Sid));
                // The dude walks here (the running art is not modeled): the plate shows and the walk stops.
                state = state with { Noticed = true }; stop = true;
            }
            if (distance == 0 && !Inactive(state))
            {
                TrapEvent shot = CheckHit(trap, hex, random);
                events.Add(shot); damage += shot.Damage;
                state = state with { Sprung = true };
            }
            changed[(CurrentMap, trap.Sid)] = state;
        }
        if (damage > 0 && damage >= HitPoints) return new(events.ToArray(), stop, true);
        foreach (var pair in changed) _trapStates[pair.Key] = pair.Value;
        _playerDamage += damage;
        return new(events.ToArray(), stop, false);
    }

    // Check_Hit: do_check(AG, 0) dodges and the spear flies 3 hexes past; else critter_dmg(random(1, 4)) bypassing armor
    // (actionDamage then takes the amount as it is) and it lands at the dude's feet.
    private TrapEvent CheckHit(TempleTrap trap, int hex, ICombatRandom random)
    {
        int agility = PlayerStats().Special.Agility;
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
        TrapEvent shot = CheckHit(trap, Location.Hex, random);
        var events = new[] { new TrapEvent(TrapEventKind.SetOff, sid), shot };
        if (shot.Damage > 0 && shot.Damage >= HitPoints) return new(events, false, true);
        _trapStates[(CurrentMap, sid)] = state with { Sprung = true };
        _playerDamage += shot.Damage;
        return new(events, false, false);
    }

    private void ResetTraps() => _trapStates.Clear();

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
