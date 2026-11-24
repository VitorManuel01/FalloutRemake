using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public sealed record ToxicElevatorStop(int Floor, ActorLocation Destination);
public sealed record ToxicMachineResult(DoorUseStatus Status, int MessageId = 0, SkillRollOutcome? Outcome = null, int Experience = 0);
public sealed record SavedToxicElevator([property: JsonRequired] bool Powered, bool LockExperienceAwarded = false);

internal sealed record KlamathElevatorProfile(MapObject Generator, MapObject Gate, MapObject BasementDoor)
{
    internal const int Map = PrologueWorldMap.ToxicCaves, PowerGlobal = 601, LockExperience = 85;
    private const int GeneratorSid = 0x03000000, GateSid = 0x03000001, DoorPid = 0x020001D6;

    internal static KlamathElevatorProfile? Read(MapDocument map)
    {
        if (map.Prefix.Header.MapIndex != Map || !KlamathGeckos.VerifiedMap(map)) return null;
        bool Program(int sid, int index, string path, string sha, int size) => map.ScriptBindings.Any(binding => binding.Sid == sid && binding.Index == index
            && binding.Program.Path == path && binding.Program.Sha256 == sha && binding.Program.Size == size);
        bool Spatial(int sid, int elevation, int tile) => Program(sid, 167, "scripts/zselev01.int", "44BC8034E4D4DF1B7EF37190533A55434D043A9E36D352DDA289EA2793B8311C", 556)
            && map.ActiveScripts.Any(script => script.Sid == sid && script.TypeWords.Length == 2
                && (script.TypeWords[0] >> 29 & 7) == elevation && (script.TypeWords[0] & 0x3FFFFFF) == tile && script.TypeWords[1] == 0);
        MapObject? At(int pid, int sid, int elevation, int tile) => map.ObjectLayers.SelectMany(layer => layer.Objects)
            .SingleOrDefault(obj => obj.Header.Pid == pid && obj.Header.Sid == sid && obj.Header.Elevation == elevation && obj.Header.Tile == tile);
        bool Stub(int elevation, int tile, int level) => At(0x0200050D, -1, elevation, tile) is { } stub
            && stub.State.GetValueOrDefault("elevatorType", -1) == 13 && stub.State.GetValueOrDefault("elevatorLevel", -1) == level;
        if (!Program(GeneratorSid, 1200, "scripts/kcgnratr.int", "6579DE409BD6F0EF7EC2BCA44F25B96DD5D4D717FFCA057B49132BAB51DA4341", 1494)
            || !Program(GateSid, 1201, "scripts/kclvatr.int", "B3D2476BB811883CFC25246F87005818D16CF9CF77226AED37A4A31BF305C4A2", 2854)
            || !Spatial(0x01000012, 1, 15652) || !Spatial(0x01000013, 2, 14080) || !Stub(1, 15654, 0) || !Stub(2, 14082, 1)
            || At(0x02000290, GeneratorSid, 1, 18647) is not { } generator || At(DoorPid, GateSid, 1, 15852) is not { } gate
            || At(DoorPid, -1, 2, 14280) is not { } basement) return null;
        return new(generator, gate, basement);
    }

    internal static bool IsTrigger(ActorLocation location) => location.Map == Map && (location.Elevation, location.Hex) is (1, 15652) or (2, 14080);
    internal static IReadOnlyList<ToxicElevatorStop> Stops { get; } = Array.AsReadOnly(new[]
    {
        new ToxicElevatorStop(1, new ActorLocation(Map, 1, 16052, 2)),
        new ToxicElevatorStop(2, new ActorLocation(Map, 2, 14480, 2)),
    });
}

public sealed partial class WorldSession
{
    private KlamathElevatorProfile? _toxicElevator;
    private SavedToxicElevator? _toxicElevatorState;
    public bool ToxicElevatorPowered => _toxicElevatorState?.Powered == true;
    public MapObject? ToxicGenerator => CurrentMap == KlamathElevatorProfile.Map ? _toxicElevator?.Generator : null;
    public MapObject? ToxicElevatorDoor => CurrentMap == KlamathElevatorProfile.Map ? _toxicElevator?.Gate : null;
    private int ToxicElevatorExperience => _toxicElevatorState?.LockExperienceAwarded == true ? KlamathElevatorProfile.LockExperience : 0;

    private void BindToxicElevator(MapDocument map, DoorSession doors)
    {
        _toxicElevator = KlamathElevatorProfile.Read(map);
        if (_toxicElevator is { } lift) doors.UsePoweredDoor(lift.Gate.Key, () => ToxicElevatorPowered);
    }

    private DoorUseStatus ToxicMachineAccess(MapObject source, bool moving)
    {
        if (moving || InCombat || OnWorldMap || HitPoints <= 0) return DoorUseStatus.Busy;
        return source.Header.Elevation == Location.Elevation && FalloutGrid.Distance(Location.Hex, source.Header.Tile) == 1
            ? DoorUseStatus.Ready : DoorUseStatus.TooFar;
    }

    private SkillCheckResult CheckToxicMachineSkill(int skill, int modifier, ICombatRandom? random) => PercentileSkillCheck.Roll(
        Sheet.Skill(skill), modifier, Sheet.CriticalChance, CriticalRules.CriticalsAllowed(GameTime),
        () => random?.Between(1, 100) ?? Random.Shared.Next(1, 101));

    private static bool MachineSkillPassed(SkillRollOutcome outcome) => outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess;

    private PrologueSkillUseResult RepairToxicGenerator(MapObject generator, bool moving, ICombatRandom? random)
    {
        DoorUseStatus access = ToxicMachineAccess(generator, moving);
        if (access != DoorUseStatus.Ready) return new(access == DoorUseStatus.TooFar ? PrologueSkillUseStatus.TooFar : PrologueSkillUseStatus.Busy);
        SkillCheckResult check = CheckToxicMachineSkill(CharacterSkill.Repair, -40, random);
        bool repaired = MachineSkillPassed(check.Outcome);
        if (repaired) _toxicElevatorState ??= new SavedToxicElevator(Powered: true);
        return new(PrologueSkillUseStatus.Ready, MessageId: repaired ? 400 : 401, Check: check);
    }

    public ToxicMachineResult UseToxicLockpick(string key, bool moving)
    {
        if (ToxicElevatorDoor is not { } gate || gate.Key != key) return new(DoorUseStatus.NoDoor);
        DoorUseStatus status = Current.Doors.CanLockpick(key, Location.Hex, Location.Elevation, moving || InCombat || OnWorldMap || HitPoints <= 0);
        return new(status, status == DoorUseStatus.Unpowered ? 501 : status == DoorUseStatus.ElectronicLock ? 503 : 0);
    }

    public ToxicMachineResult UseToxicTool(string key, CarriedItem tool, bool moving, ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(tool); ArgumentNullException.ThrowIfNull(random);
        MapObject? generator = ToxicGenerator, gate = ToxicElevatorDoor;
        MapObject? target = generator?.Key == key ? generator : gate?.Key == key ? gate : null;
        if (target == null) return new(DoorUseStatus.Unavailable);
        DoorUseStatus access = ToxicMachineAccess(target, moving);
        if (access != DoorUseStatus.Ready) return new(access);
        CarriedItem? actual = Carried.FirstOrDefault(item => item.Map == tool.Map && item.OwnerKey == tool.OwnerKey && item.Source.Key == tool.Source.Key);
        if (actual == null) return new(DoorUseStatus.Unavailable);
        int pid = actual.Source.Header.Pid;
        if (target == generator)
        {
            if (pid is not (75 or 308)) return new(DoorUseStatus.Unavailable);
            PrologueSkillUseResult repair = RepairToxicGenerator(target, moving, random);
            return new(DoorUseStatus.Ready, repair.MessageId, repair.Check?.Outcome);
        }
        if (!ToxicElevatorPowered) return new(DoorUseStatus.Unpowered, 501);
        if (pid == 20) return new(DoorUseStatus.Ready, 500);
        if (pid is not (77 or 411) || Current.Doors.Get(key) is not { } door) return new(DoorUseStatus.Unavailable);

        bool locking = !door.IsLocked;
        SkillRollOutcome outcome = CheckToxicMachineSkill(CharacterSkill.Lockpick, pid == 77 ? -40 : -20, random).Outcome;
        if (!MachineSkillPassed(outcome))
        {
            if (!locking && outcome == SkillRollOutcome.CriticalFailure)
            {
                Current.Doors.SetScriptedState(key, door with { OpenFlags = door.OpenFlags | DoorSession.Jammed });
                return new(DoorUseStatus.Ready, 171, outcome);
            }
            return new(DoorUseStatus.Ready, locking ? 190 : 172, outcome);
        }

        // objectUnlock leaves JAMMED set until objectOpenClose operates the unlocked door.
        Current.Doors.SetScriptedState(key, door with { OpenFlags = locking ? door.OpenFlags | DoorSession.Locked : door.OpenFlags & ~DoorSession.Locked });
        int award = ToxicElevatorExperience == 0 ? KlamathElevatorProfile.LockExperience : 0;
        _toxicElevatorState = new SavedToxicElevator(Powered: true, LockExperienceAwarded: true);
        if (award != 0) GainExperience(award);
        return new(DoorUseStatus.Ready, locking ? 189 : 170, outcome, award);
    }

    public IReadOnlyList<ToxicElevatorStop> ToxicElevatorStops => _toxicElevator != null && !InCombat && !OnWorldMap
        && KlamathElevatorProfile.IsTrigger(Location) ? KlamathElevatorProfile.Stops : Array.Empty<ToxicElevatorStop>();

    public ExitOption UseToxicElevator(int floor, bool moving)
    {
        if (moving || InCombat || OnWorldMap || HitPoints <= 0) return new(ExitStatus.Busy);
        if (_toxicElevator == null || ToxicElevatorStops.FirstOrDefault(stop => stop.Floor == floor) is not { } selected) return new(ExitStatus.NoExit);
        ActorLocation destination = selected.Destination;
        if (!Current.Travel.CanArrive(destination)) return new(ExitStatus.BlockedDestination, destination);
        if (Location.Elevation != destination.Elevation)
        {
            string departingDoor = Location.Elevation == 1 ? _toxicElevator.Gate.Key : _toxicElevator.BasementDoor.Key;
            if (Current.Doors.Get(departingDoor) is { IsOpen: true } door)
                Current.Doors.SetScriptedState(departingDoor, door with { Flags = door.Flags & ~DoorSession.OpenDoorMask, OpenFlags = door.OpenFlags & ~1 });
        }
        Current.Travel.Arrive(destination);
        StepSmiley(destination, Array.Empty<int>());
        return new(ExitStatus.Ready, destination);
    }

    private int? ToxicElevatorLocal(int map, int sid, int index)
    {
        if (map != KlamathElevatorProfile.Map || _toxicElevator is not { } lift || sid != lift.Gate.Header.Sid || !_enteredMaps.Contains(map)) return null;
        return index switch
        {
            0 => _areas[map].Doors.Get(lift.Gate.Key)!.IsLocked ? 0 : 1,
            1 or 3 => 1,
            5 => ToxicElevatorExperience == 0 ? 0 : 1,
            _ => null,
        };
    }

    // Older saves kept the inactive script's exact MAP door record (closed but unlocked).
    private SavedDoorSession NormalizeToxicElevatorDoor(SavedArea area, SavedToxicElevator? state)
    {
        if (state != null || area.Map != KlamathElevatorProfile.Map || _toxicElevator is not { } lift || area.Session.Doors == null) return area.Session;
        return area.Session with { Doors = area.Session.Doors.Select(row => row?.Key == lift.Gate.Key
            && row.Flags == lift.Gate.Header.Flags && row.OpenFlags == lift.Gate.State["openFlags"]
            ? row with { OpenFlags = row.OpenFlags | DoorSession.Locked } : row!).ToArray() };
    }

    private void RestoreToxicElevator(SavedToxicElevator? state)
    {
        if (_toxicElevator == null)
        {
            if (state != null) throw new InvalidDataException("Checkpoint elevator requires the verified Toxic Caves machinery.");
            return;
        }
        DoorState gate = _areas[KlamathElevatorProfile.Map].Doors.Get(_toxicElevator.Gate.Key)!;
        if (state is { Powered: false } || state != null && !_enteredMaps.Contains(KlamathElevatorProfile.Map)
            || state == null && (gate.IsJammed || gate.IsOpen || !gate.IsLocked)
            || state?.LockExperienceAwarded != true && (gate.IsOpen || !gate.IsLocked))
            throw new InvalidDataException("Checkpoint Toxic Caves power and electronic lock do not match the elevator door.");
        _toxicElevatorState = state;
    }
}
