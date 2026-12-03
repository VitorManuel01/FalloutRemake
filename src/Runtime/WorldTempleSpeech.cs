using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record SavedTempleProgress([property: JsonRequired] string Profile, [property: JsonRequired] ScriptStateSnapshot Scripts,
    [property: JsonRequired] NpcDepartureSnapshot Departure, [property: JsonRequired] bool InitialGateOpen);
public enum TempleWorldStatus { Ready, Unsupported, AlreadyAccepted, Busy, TooFar, Unavailable, Stale, Occupied, Blocked, NotWalking, NotWaiting, Complete, Invalid, DoorRequired }
public sealed record TempleSpeechCommitPlan(Guid WorldToken, Guid TempleToken, long Revision, string WorldStamp,
    TempleNpcDepartureProfile Profile, ScriptStateSnapshot Accepted, int Intelligence, bool SpeechTagged);
public sealed record TempleSpeechProposal(TempleWorldStatus Status, TempleSpeechCommitPlan? Plan = null);
public sealed record TempleWorldAdvance(TempleWorldStatus Status, int AppliedTicks = 0, int UnusedTicks = 0);
public sealed record TempleNpcRouteInfo(TempleWorldStatus Status, int[] Tiles, int? BlockedHex = null, string? TargetKey = null);

/// <summary>How the final challenge was passed: Cameron's Speech branch (G10=2) or the won unarmed duel (G10=1).</summary>
public enum TempleTrialPath { Speech, Duel }

internal sealed class TempleWorldProgress
{
    internal TempleNpcDepartureProfile Profile { get; }
    internal NpcDepartureSnapshot Departure { get; }
    internal bool InitialGateOpen { get; }
    internal TempleTrialPath Path { get; }
    internal MapObject Actor { get; }
    private readonly DoorState _gate;
    internal TempleWorldProgress(TempleNpcDepartureProfile profile, NpcDepartureSnapshot departure, bool initialGateOpen, TempleTrialPath path = TempleTrialPath.Speech)
    {
        profile.Validate(departure); Profile = profile; Departure = departure; InitialGateOpen = initialGateOpen; Path = path;
        Actor = profile.Actor(departure);
        var gate = profile.Gate(departure);
        _gate = departure.Phase == NpcDeparturePhase.ToGate && initialGateOpen ? gate with
        { Flags = gate.Flags | DoorSession.OpenDoorMask, OpenFlags = gate.OpenFlags | 1 } : gate;
    }
    internal ScriptStateSnapshot Scripts()
    {
        var state = Profile.Speech.CreateInitial();
        var writes = (Path == TempleTrialPath.Speech ? Profile.Speech.AcceptanceWrites() : Profile.Speech.DuelWrites()).Append(new ScriptVariableWrite(ScriptVariableScope.ScriptLocal,
            Profile.ActorKey, 14, (int)Departure.Phase)).ToArray();
        if (state.Apply(writes, state.SessionToken, 0) != ScriptWriteStatus.Ready) throw new InvalidDataException("Temple progress script projection failed.");
        return state.Capture();
    }
    internal DoorState Gate() => _gate;
    internal SavedTempleProgress Capture() => new(Profile.Fingerprint, Scripts(), Departure, InitialGateOpen);
    internal static TempleWorldProgress Restore(TempleNpcDepartureProfile profile, SavedTempleProgress saved)
    {
        if (saved == null || saved.Profile != profile.Fingerprint) throw new InvalidDataException("Unsupported Temple world profile.");
        // Expected values are generated from the path and phase; L14 can never disagree with pose or event, and the
        // variables tell which path passed the challenge.
        foreach (TempleTrialPath path in Enum.GetValues<TempleTrialPath>())
        {
            var candidate = new TempleWorldProgress(profile, saved.Departure, saved.InitialGateOpen, path);
            if (saved.Scripts != null && JsonSerializer.Serialize(saved.Scripts) == JsonSerializer.Serialize(candidate.Scripts())) return candidate;
        }
        throw new InvalidDataException("Temple script variables disagree with NPC phase.");
    }
}

public sealed partial class WorldSession
{
    private TempleWorldProgress? _templeProgress;
    private readonly Func<MapDocument, TempleNpcDepartureProfile>? _templeProfile;
    private (int Map, int Elevation, string ActorKey, long DoorRev, bool GateOpen, TempleDuelOutcome Duel, int Unlocked, int Defeated, int Scenery, int Traps, int Globals, HexNavigation Nav)? _templeNpcNavCache;
    public Guid TempleToken { get; private set; } = Guid.NewGuid();
    public long TempleRevision { get; private set; }
    public SavedTempleProgress? TempleProgress => _templeProgress?.Capture();
    public NpcDepartureSnapshot? TempleDeparture => _templeProgress?.Departure;
    public string? TempleDepartureActorKey => _templeProgress?.Profile.ActorKey;
    public string? TempleDepartureGateKey => _templeProgress?.Profile.GateKey;
    public TempleTrialPath? TempleTrial => _templeProgress?.Path;
    private HexNavigation CachedTempleNpcNavigation(string actorKey)
    {
        bool gateOpen = _templeProgress?.Gate().IsOpen == true;
        long doorRev = Current.Doors.Revision;
        int unlocked = _keyUnlocked.Count;
        int defeated = _defeated.Count;
        int scenery = Current.Scenery.Capture().Length;
        int traps = Traps.Count;
        int globals = _scriptGlobals.Count;
        if (_templeNpcNavCache is { } c
            && c.Map == CurrentMap && c.Elevation == 2 && c.ActorKey == actorKey
            && c.DoorRev == doorRev && c.GateOpen == gateOpen && c.Duel == _duelOutcome
            && c.Unlocked == unlocked && c.Defeated == defeated && c.Scenery == scenery
            && c.Traps == traps && c.Globals == globals)
        {
            return c.Nav;
        }
        HexNavigation nav = Current.Doors.NavigationForNpc(2, actorKey);
        _templeNpcNavCache = (CurrentMap, 2, actorKey, doorRev, gateOpen, _duelOutcome, unlocked, defeated, scenery, traps, globals, nav);
        return nav;
    }
    public TempleNpcRouteInfo InspectTempleNpcRoute(bool allowDetour = false)
    {
        if (_templeProgress == null || CurrentMap != 3 || Location.Elevation != 2) return new(TempleWorldStatus.Unavailable,Array.Empty<int>());
        var state = _templeProgress.Departure;
        if (state.Phase == NpcDeparturePhase.Hidden) return new(TempleWorldStatus.Complete,Array.Empty<int>());
        if (state.Phase == NpcDeparturePhase.GateDelay) return new(TempleWorldStatus.NotWalking,Array.Empty<int>());
        string? target = state.Phase == NpcDeparturePhase.ToGate ? _templeProgress.Profile.GateKey : null;
        var nav = CachedTempleNpcNavigation(_templeProgress.Profile.ActorKey);
        int[] tiles;
        if (state.DetourHex is int detourHex)
        {
            int goal = _templeProgress.Profile.Route(state.Phase)[^1];
            HexRoute detour = nav.FindRoute(detourHex, goal, h => h == Location.Hex);
            tiles = detour.Status == RouteStatus.Ready ? detour.Tiles : nav.FindRoute(detourHex, goal).Tiles;
            if (tiles.Length < 2) return new(TempleWorldStatus.Occupied, new[] { detourHex }, detourHex, target);
        }
        else
        {
            tiles = _templeProgress.Profile.Route(state.Phase).Skip(state.RouteIndex).ToArray();
            if (allowDetour && tiles.Skip(1).Any(h => h == Location.Hex || !nav.Walkable(h)))
            {
                int currentHex = _templeProgress.Actor.Header.Tile;
                int goal = _templeProgress.Profile.Route(state.Phase)[^1];
                HexRoute detour = nav.FindRoute(currentHex, goal, h => h == Location.Hex);
                if (detour.Status == RouteStatus.Ready && detour.Tiles.Length >= 2)
                    tiles = detour.Tiles;
            }
        }
        foreach (int hex in tiles.Skip(1))
        {
            if (hex == Location.Hex) return new(TempleWorldStatus.Occupied,tiles,hex,target);
            if (!nav.Walkable(hex)) return new(TempleWorldStatus.Blocked,tiles,hex,target);
        }
        return new(TempleWorldStatus.Ready,tiles,TargetKey: target);
    }
    public MapObject EffectiveObject(int map, MapObject source) => map == 3 && _templeProgress?.Profile.ActorKey == source.Key
        ? _templeProgress.Actor
        : SignVisibility(map, FloorVisibility(map, ScriptVisibility(map, DefeatedObject(map, ProjectRatCollapse(map, ProjectSmiley(map, ProjectGrazing(map, ProjectKlamathFollower(map, ProjectSulik(map, ProjectKlintTotem(map, ProjectAuthoredCritter(map, source)))))))))));
    // KLA-001 slice 34: a loose MAP item that was picked up is no longer drawn where it lay.
    private MapObject FloorVisibility(int map, MapObject projected) => _areas.TryGetValue(map, out WorldArea? area)
        && area.Items.IsFloorItem(projected.Key) && !area.Items.FloorItemPresent(projected.Key)
        ? projected with { Header = projected.Header with { Flags = projected.Header.Flags | HexNavigation.Hidden } } : projected;
    private DoorState? TempleGate(int map, string key) => map != 3 ? null
        : _templeProgress?.Profile.GateKey == key ? _templeProgress.Gate()
        : _duelProfile?.GateKey == key && _duelOutcome != TempleDuelOutcome.None && !_keyUnlocked.Contains(key) ? _duelProfile.LockedGate() : null;
    private string TempleWorldStamp() => Convert.ToHexString(SHA256.HashData(CheckpointFile.Encode(Capture("temple-transaction"))));
    private TempleWorldStatus TempleSpeechPreflight(TempleNpcDepartureProfile? profile, ScriptStateSnapshot? accepted, bool moving, int intelligence, bool tagged)
    {
        if (_templeProgress != null || _duelOutcome != TempleDuelOutcome.None) return TempleWorldStatus.AlreadyAccepted;
        if (moving) return TempleWorldStatus.Busy;
        // actemvil Node003 offers line 165 only with Speech tagged (metarule 40, skill 14) at the IN 4+ option level, and
        // Node015 then passes on "tagged or roll succeeded". The values must be those of the playing character.
        if (profile == null || accepted == null || intelligence is < 4 or > 10 || !tagged
            || intelligence != Character.Effective.Intelligence || tagged != Character.TempleSpeechTag
            || profile.Speech.Classify(accepted) != TempleSpeechState.Accepted) return TempleWorldStatus.Unsupported;
        if (CurrentMap != 3 || Location.Elevation != 2 || !profile.Matches(Current.Map)) return TempleWorldStatus.Unavailable;
        var initial = profile.Actor(new(1, profile.Fingerprint, NpcDeparturePhase.ToGate, 0, 0));
        if (FalloutGrid.Distance(Location.Hex, initial.Header.Tile) != 1) return TempleWorldStatus.TooFar;
        var gate = Current.Doors.Get(profile.GateKey);
        if (gate == null || gate.IsLocked || gate.IsJammed || !Current.Travel.CanArrive(Location)
            || Current.Doors.Navigation(2).IsExit(Location.Hex)) return TempleWorldStatus.Unavailable;
        return TempleWorldStatus.Ready;
    }
    public TempleSpeechProposal PrepareTempleSpeech(TempleNpcDepartureProfile profile, ScriptStateSnapshot accepted, bool moving, int intelligence, bool speechTagged)
    {
        var status = TempleSpeechPreflight(profile, accepted, moving, intelligence, speechTagged);
        if (status != TempleWorldStatus.Ready) return new(status);
        // Clone the variable arrays; the proposal must not share mutable snapshot arrays with its caller.
        var state = profile.Speech.CreateInitial(); state.Restore(accepted);
        return new(status, new(SessionToken, TempleToken, TempleRevision, TempleWorldStamp(), profile, state.Capture(), intelligence, speechTagged));
    }
    public TempleWorldStatus CommitTempleSpeech(TempleSpeechCommitPlan? plan, bool moving)
    {
        if (plan == null || plan.WorldToken != SessionToken || plan.TempleToken != TempleToken || plan.Revision != TempleRevision)
            return TempleWorldStatus.Stale;
        var status = TempleSpeechPreflight(plan.Profile, plan.Accepted, moving, plan.Intelligence, plan.SpeechTagged);
        if (status != TempleWorldStatus.Ready) return status;
        if (plan.WorldStamp != TempleWorldStamp()) return TempleWorldStatus.Stale;
        var departure = plan.Profile.Begin(plan.Accepted);
        var candidate = new TempleWorldProgress(plan.Profile, departure.Capture(), Current.Doors.Get(plan.Profile.GateKey)!.IsOpen);
        // All validation precedes this single aggregate replacement. Doors and blockers read its projection.
        _templeProgress = candidate; TempleRevision++; return TempleWorldStatus.Ready;
    }
    private TempleWorldStatus TempleActionGuard(Guid token, long revision, bool moving)
    {
        if (token != TempleToken || revision != TempleRevision) return TempleWorldStatus.Stale;
        if (_templeProgress == null || CurrentMap != 3 || Location.Elevation != 2) return TempleWorldStatus.Unavailable;
        return moving ? TempleWorldStatus.Busy : TempleWorldStatus.Ready;
    }
    public TempleWorldStatus StepTempleNpc(Guid token, long revision, bool moving, bool allowDetour = false)
    {
        var guard = TempleActionGuard(token, revision, allowDetour ? false : moving); if (guard != TempleWorldStatus.Ready) return guard;
        var current = _templeProgress!; var state = current.Departure;
        if (state.Phase == NpcDeparturePhase.Hidden) return TempleWorldStatus.Complete;
        if (state.Phase is not (NpcDeparturePhase.ToGate or NpcDeparturePhase.ToMiddle or NpcDeparturePhase.ToExit))
            return TempleWorldStatus.NotWalking;

        var npcNav = CachedTempleNpcNavigation(current.Profile.ActorKey);
        int[] canonRoute = current.Profile.Route(state.Phase);
        int? playerBlock = (CurrentMap == 3 && Location.Elevation == 2) ? Location.Hex : null;

        if (state.DetourHex == null)
        {
            int canonNext = canonRoute[state.RouteIndex + 1];
            bool playerBlockingNext = playerBlock.HasValue && playerBlock.Value == canonNext;
            if (!playerBlockingNext && npcNav.Walkable(canonNext))
            {
                var candidate = current.Profile.Restore(state);
                var result = candidate.Step(candidate.SessionToken, candidate.Revision, Location);
                if (result != NpcDepartureStatus.Ready) return result switch
                { NpcDepartureStatus.Occupied => TempleWorldStatus.Occupied, NpcDepartureStatus.Complete => TempleWorldStatus.Complete, _ => TempleWorldStatus.NotWalking };
                _templeProgress = new(current.Profile, candidate.Capture(), current.InitialGateOpen, current.Path); TempleRevision++;
                return TempleWorldStatus.Ready;
            }
            if (!allowDetour)
                return playerBlockingNext ? TempleWorldStatus.Occupied : TempleWorldStatus.Blocked;
        }

        int currentHex = current.Actor.Header.Tile;
        int goalHex = canonRoute[^1];
        HexRoute detour = npcNav.FindRoute(currentHex, goalHex, playerBlock is int pHex ? h => h == pHex : null);
        if (detour.Status != RouteStatus.Ready || detour.Tiles.Length < 2)
        {
            return playerBlock.HasValue && FalloutGrid.Distance(currentHex, playerBlock.Value) <= 1
                ? TempleWorldStatus.Occupied
                : TempleWorldStatus.Blocked;
        }

        int nextHex = detour.Tiles[1];
        int rot = Enumerable.Range(0, 6).Single(d => FalloutGrid.Neighbor(currentHex, d) == nextHex);
        NpcDepartureSnapshot nextSnapshot;
        if (nextHex == goalHex)
        {
            nextSnapshot = state.Phase switch
            {
                NpcDeparturePhase.ToGate => new(1, current.Profile.Fingerprint, NpcDeparturePhase.GateDelay, 0, TempleNpcDepartureProfile.DelayTicks),
                NpcDeparturePhase.ToMiddle => new(1, current.Profile.Fingerprint, NpcDeparturePhase.ToExit, 0, 0),
                _ => new(1, current.Profile.Fingerprint, NpcDeparturePhase.Hidden, 0, 0)
            };
        }
        else
        {
            int rejoin = Array.IndexOf(canonRoute, nextHex);
            nextSnapshot = rejoin > state.RouteIndex && rejoin < canonRoute.Length - 1
                ? state with { RouteIndex = rejoin, DetourHex = null, DetourRotation = null }
                : state with { DetourHex = nextHex, DetourRotation = rot };
        }
        current.Profile.Validate(nextSnapshot);
        _templeProgress = new(current.Profile, nextSnapshot, current.InitialGateOpen, current.Path); TempleRevision++;
        return TempleWorldStatus.Ready;
    }
    public TempleWorldAdvance AdvanceTempleNpcTime(int ticks, Guid token, long revision, bool moving)
    {
        var guard = TempleActionGuard(token, revision, moving); if (guard != TempleWorldStatus.Ready) return new(guard);
        var current = _templeProgress!; var candidate = current.Profile.Restore(current.Departure);
        var result = candidate.AdvanceDelay(ticks, candidate.SessionToken, candidate.Revision);
        if (result.Status != NpcDepartureStatus.Ready) return new(result.Status == NpcDepartureStatus.Invalid ? TempleWorldStatus.Invalid : TempleWorldStatus.NotWaiting);
        _templeProgress = new(current.Profile, candidate.Capture(), current.InitialGateOpen, current.Path); TempleRevision++;
        return new(TempleWorldStatus.Ready, result.AppliedTicks, result.UnusedTicks);
    }
    private void RestoreTempleProgress(SavedTempleProgress? saved)
    {
        if (saved == null) return;
        if (!_areas.TryGetValue(3, out var area) || _templeProfile == null) throw new InvalidDataException("Temple progress requires its source-bound profile resolver.");
        var profile = _templeProfile(area.Map);
        if (!profile.Matches(area.Map)) throw new InvalidDataException("Temple progress source MAP mismatch.");
        var candidate = TempleWorldProgress.Restore(profile, saved); var gate = area.Doors.Get(profile.GateKey); var expected = candidate.Gate();
        if (gate == null || gate.Flags != expected.Flags || gate.OpenFlags != expected.OpenFlags)
            throw new InvalidDataException("Saved gate disagrees with Temple progress.");
        _templeProgress = candidate;
    }
}
