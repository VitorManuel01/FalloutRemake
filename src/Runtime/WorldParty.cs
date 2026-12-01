using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// acdog's destroy_p_proc (Vanilla offset 2974, RPU 994, the same code): set_global_var(191, 4); if (cur_map_index == 35)
/// set_map_var(7, 1). Only the jump past the map var differs (Vanilla 3022, RPU 1042).
/// </summary>
public static class SmokeDeathProfile
{
    public const int DeadValue = 4, MapVariable = 7;
    private const int Any = ArroyoHostilityProfile.Any;
    private static readonly (ushort, int?)[] Destroy =
    {
        (0x802B, null), (0xC001, ArroyoSmokeProfile.DogGlobal), (0xC001, DeadValue), (0x80C6, null), (0xC001, Any), (0x8101, null),
        (0xC001, ArroyoSmokeProfile.GardenMap), (0x8033, null), (0x802F, null), (0xC001, MapVariable), (0xC001, 1), (0x80C4, null),
    };

    /// <summary>True when acdog's destroy_p_proc is the audited span and its jump lands right after it.</summary>
    public static bool Verify(IntProgram program)
    {
        int body = program.Procedures.FirstOrDefault(p => p.Name == "destroy_p_proc")?.BodyOffset ?? -1;
        if (body < 0 || ArroyoHostilityProfile.Match(program, body, Destroy) is not { } found) return false;
        return found[4].OperandBits == found[^1].Offset + found[^1].Length;
    }
}

public sealed partial class WorldSession
{
    // Where the presentation draws each follower (CE keeps party members on the map beside the dude); not saved.
    private readonly Dictionary<(int Map, string Key), int> _followerHexes = new();

    /// <summary>
    /// CMP-001: the party members on the current map that join the dude's fights. Smoke while he follows in argarden (acdog
    /// LVAR 0 == 1 on map 35, team 0 from party_add); on any other map acdog takes him out of the party.
    /// </summary>
    public IReadOnlyList<MapObject> PartyMembers()
    {
        var members = new List<MapObject>();
        if (CurrentMap == ArroyoSmokeProfile.GardenMap && Smoke == SmokeStatus.Following && SmokeSource() is { } source)
            Add(source.Dog);
        foreach (var member in _companionEquipment.OrderBy(m => m.Key.Key, StringComparer.Ordinal))
            if ((member.Value.Position?.Map ?? member.Key.Map) == CurrentMap
                && !SulikWaiting(CurrentMap, member.Key.Key) && CompanionActor(CurrentMap, member.Key.Key) is { } human) Add(human);
        return members;

        void Add(MapObject member)
        {
            if (IsDefeated(CurrentMap, member.Key) || ScriptHidden(CurrentMap, member.Key)) return;
            MapObject effective = EffectiveObject(CurrentMap, member);
            if (effective.Header.Elevation == Location.Elevation) members.Add(effective);
        }
    }

    /// <summary>The verified party critter of a map (Smoke on argarden), for checkpoint corpses and survivors.</summary>
    private bool PartyCritter(int map, MapObject critter) =>
        CompanionAt(map, critter.Key) != null || map == ArroyoSmokeProfile.GardenMap && critter.Key == SmokeKey;

    private bool ValidPartyKiller(int map, int elevation, string key) =>
        CompanionActor(map, key)?.Header.Elevation == elevation
        || SulikTravelMap(map) && elevation == 0 && _companionEquipment.TryGetValue((PrologueWorldMap.Downtown, key), out var sulik)
            && sulik.TravelsInKlamath // a prior kill remains legitimate after he has moved to the other map
        || map == ArroyoSmokeProfile.GardenMap && SmokeSource() is { } smoke && smoke.Dog.Key == key && smoke.Dog.Header.Elevation == elevation;

    /// <summary>The presentation tells where it draws a follower; the next fight places him there when the hex is free.</summary>
    public void SetFollowerHex(string key, int hex)
    {
        if (PartyMembers().Any(m => m.Key == key) && HexNavigation.Valid(hex)) _followerHexes[(CurrentMap, key)] = hex;
    }

    /// <summary>
    /// The hex a party member fights from: where it was drawn when that hex is free and near the dude, otherwise the nearest
    /// free hex around him (breadth first over walkable hexes, CE's followers stand beside the dude).
    /// </summary>
    private int? PartyCombatHex(MapObject member, ISet<int> occupied)
    {
        HexNavigation navigation = Current.Doors.NavigationForNpc(Location.Elevation, member.Key);
        bool Free(int hex) => HexNavigation.Valid(hex) && !occupied.Contains(hex) && !navigation.IsExit(hex) && navigation.Walkable(hex);
        if (SulikAt(CurrentMap)?.Key == member.Key && Free(member.Header.Tile) && FalloutGrid.Distance(member.Header.Tile, Location.Hex) <= 9)
            return member.Header.Tile;
        if (_followerHexes.TryGetValue((CurrentMap, member.Key), out int drawn) && Free(drawn) && FalloutGrid.Distance(drawn, Location.Hex) <= 8) return drawn;
        var seen = new HashSet<int> { Location.Hex };
        var queue = new Queue<int>(new[] { Location.Hex });
        while (queue.Count > 0 && seen.Count < 400)
        {
            int hex = queue.Dequeue();
            for (int direction = 0; direction < 6; direction++)
            {
                if (FalloutGrid.Neighbor(hex, direction) is not int next || !seen.Add(next)
                    || navigation.IsExit(next) || !navigation.Walkable(next)) continue;
                if (Free(next)) return next;
                queue.Enqueue(next);
            }
        }
        return null;
    }

    /// <summary>The party members as team-0 combatants the player controls, each on a free hex (none fit: it stays out).</summary>
    private IEnumerable<CombatantState> PartyCombatants(ISet<int> occupied)
    {
        foreach (MapObject member in PartyMembers())
        {
            if ((PartyActorPrototype(CurrentMap, member) ?? Current.Map.Prototypes.FirstOrDefault(p => p.Pid == member.Header.Pid)) is not { } prototype
                || PartyCombatHex(member, occupied) is not int hex) continue;
            occupied.Add(hex);
            var (weapon, ammunition) = CompanionArms(member.Key);
            // The companions-by-AI preference: its packet plays its turns (Combat Control), else the player does (CMP-001).
            AiPacket? auto = CompanionsAutomated ? CompanionPacket(CurrentMap, member, prototype) : null;
            CombatantState ally = CombatantState.FromPartyMember(member, CritterPrototypeData.Read(prototype),
                $"PID {member.Header.Pid:X8}", hex, Location.Elevation, weapon, ammunition, auto);
            if (auto != null)
            {
                EquipCompanionDrugs(ally, member.Key);
                EquipCompanionWeapons(ally, member.Key, member.Header.Fid);
            }
            if (_survivors.TryGetValue((CurrentMap, member.Key), out SurvivingCritter? hurt)) ally.SetConditions(hurt.Crippled);
            yield return ally;
        }
    }

    /// <summary>
    /// A party member after the fight: alive, it keeps its HP, crippled limbs and the hex it ended on (a survivor, saved);
    /// dead, it lies where it fell and its destroy_p_proc runs. Null when the outcome does not belong to a verified member.
    /// </summary>
    private (SurvivingCritter? Standing, DefeatedCritter? Dead)? PartyOutcome(CombatantState ally, MapObject source)
    {
        if (!PartyCritter(CurrentMap, source) || source.Header.Pid != ally.Pid) return null;
        if (!ally.Alive) return (null, new DefeatedCritter(CurrentMap, ally.Id, source.Header.Pid, ally.Elevation, ally.Hex));
        return (new SurvivingCritter(CurrentMap, ally.Id, source.Header.Pid, ally.Elevation, ally.Hex, ally.HitPoints, ally.Rotation,
            ally.Conditions & DamageFlags.Crippled), null);
    }

    /// <summary>
    /// acdog destroy_p_proc for a Smoke that just died (<see cref="SmokeDeathProfile"/>, checked with the rest of acdog by
    /// <see cref="ArroyoSmokeProfile.Verify"/>, so SmokeKey exists only for a verified dog).
    /// </summary>
    private void RunPartyDeath(int map, string key)
    {
        if (map != ArroyoSmokeProfile.GardenMap || key != SmokeKey) return;
        _scriptGlobals[ArroyoSmokeProfile.DogGlobal] = SmokeDeathProfile.DeadValue;
        if (CurrentMap == ArroyoSmokeProfile.GardenMap) _scriptMapVars[(ArroyoSmokeProfile.GardenMap, SmokeDeathProfile.MapVariable)] = 1;
        _followerHexes.Remove((map, key));
        TempleRevision++;
    }
}
