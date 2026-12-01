using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record SavedDoor(string Key, int Flags, int OpenFlags);
public sealed record SavedDoorSession(SavedDoor[] Doors, int[]? TempleLocals, int Experience);

public enum DoorUseStatus { Ready, NoDoor, Unavailable, ScriptRequired, Locked, Busy, TooFar, Occupied, Inconsistent, AtExit, Jammed, StateChanged, Unpowered, ElectronicLock }
public sealed record DoorState(MapObject Source, int Flags, int OpenFlags, bool Scripted)
{
    public bool IsOpen => (OpenFlags & 1) != 0;
    public bool IsLocked => (OpenFlags & 0x02000000) != 0;
    public bool IsJammed => (OpenFlags & 0x04000000) != 0;
}

/// <summary>Ephemeral door state; source records and MAP/PRO bytes are never changed.</summary>
public sealed class DoorSession
{
    public const int OpenDoorMask = unchecked((int)0xA0000010); // SHOOT_THRU | LIGHT_THRU | NO_BLOCK.
    public const int Locked = 0x02000000, Jammed = 0x04000000;
    private readonly MapObject[] _roots;
    private readonly HashSet<int> _scriptedPrototypes;
    private readonly Dictionary<string, DoorState> _doors = new();
    private TempleDoorAdapter? _temple;
    private string? _initialGateKey;
    private string? _templeExitKey;
    private string? _poweredDoorKey;
    private Func<bool>? _doorPowered;
    private IReadOnlyDictionary<string, TemplateDoorInstance> _templates = new Dictionary<string, TemplateDoorInstance>();
    /// <summary>KLA-001: template doors (TemplateDoorProfile) by key, with the lock their map_enter_p_proc applies.</summary>
    public IReadOnlyDictionary<string, TemplateDoorInstance> TemplateDoors => _templates;
    public string? InitialTempleGateKey => _initialGateKey;
    private long _revision;
    internal long Revision => _revision;
    private bool _resolving;
    internal Func<string, bool>? IsSceneryReplaced { get; set; }
    internal Func<MapObject, MapObject>? ProjectObject { get; set; }
    internal Func<MapObject[]>? AdditionalActors { get; set; }
    internal Func<string, DoorState?>? ProjectDoor { get; set; }
    internal Func<string, bool>? AllowTempleExitUse { get; set; }
    /// <summary>KLA-001 slice 38: the world's use_p_proc for a template door with an armed trap it handles (Traps roll).</summary>
    internal Func<string, DoorUseStatus>? TrapUse { get; set; }
    /// <summary>The XP a relocking template door's pick gives (once, from its script locals), applied by the world.</summary>
    internal Func<string, int, int>? PickAward { get; set; }
    internal Func<int, IEnumerable<int>>? HazardHexesAt { get; set; }
    public TempleDoorSnapshot? TempleDoor => _temple?.Snapshot;
    /// <summary>Raised with the XP a lock gives (the Temple door's script, pcAddExperience): the world adds Swift Learner's share.</summary>
    public event Action<int>? ExperienceGained;
    public static bool SupportsTempleDoorAdapter(MapDocument map) => TempleDoorAdapter.Match(map) != null;
    public static DoorSession FromMap(MapDocument map, bool enableTempleDoorAdapter = false)
    {
        var session = new DoorSession(map.ObjectLayers.SelectMany(l => l.Objects),
            map.Prototypes.Where(p => p.ScriptId is >= 0).Select(p => p.Pid));
        if (enableTempleDoorAdapter)
        {
            session._temple = TempleDoorAdapter.Match(map) ?? throw new InvalidDataException("Temple door adapter requires the verified original MAP, instance and script identities.");
            session._initialGateKey = TempleInitialGateProfile.Match(map)?.Key;
            session._templeExitKey = TempleExitDoorProfile.Match(map)?.Key;
            session.Reset();
        }
        return session;
    }

    public DoorSession(IEnumerable<MapObject> roots, IEnumerable<int>? scriptedPrototypes = null)
    {
        _roots = roots.ToArray(); _scriptedPrototypes = new(scriptedPrototypes ?? Array.Empty<int>()); Reset();
    }
    public DoorState? Get(string key) => ProjectDoor?.Invoke(key) ?? _doors.GetValueOrDefault(key);
    /// <summary>A script sets this door's state (the Temple Key unlocking the challenge gate); only geometry and lock bits may differ.</summary>
    internal void SetScriptedState(string key, DoorState state)
    {
        if (!_doors.TryGetValue(key, out DoorState? door) || state.Source.Key != key) throw new InvalidOperationException("Unknown door.");
        _doors[key] = state; _revision++;
    }
    public SavedDoorSession Capture() => new(_doors.Keys.Select(key => Get(key)!).OrderBy(d => d.Source.Key, StringComparer.Ordinal)
        .Select(d => new SavedDoor(d.Source.Key, d.Flags, d.OpenFlags)).ToArray(), _temple?.Snapshot.Locals.ToArray(), _temple?.Snapshot.Experience ?? 0);
    /// <param name="allowInitialGateLock">The gate may also be locked: Cameron's challenge left it closed and locked (actemvil Node009).</param>
    public void Restore(SavedDoorSession saved, bool allowInitialGateChanges = true, bool allowTempleExitChanges = false, bool allowInitialGateLock = false)
    {
        if (saved?.Doors == null || saved.Doors.Length != _doors.Count)
            throw new InvalidDataException("Checkpoint door count differs from its source MAP.");
        var restored = new Dictionary<string, DoorState>();
        foreach (SavedDoor value in saved.Doors)
        {
            if (value == null || value.Key == null || !_doors.TryGetValue(value.Key, out DoorState? source) || restored.ContainsKey(value.Key))
                throw new InvalidDataException("Checkpoint contains an unknown or duplicate door key.");
            bool adapted = _temple?.SourceKey == value.Key;
            bool template = _templates.TryGetValue(value.Key, out TemplateDoorInstance? instance) && (!instance.TrapArmed || instance.Script.NoticeVariable != null);
            // A picked template door: locked by map_enter, now unlocked (or jammed while still locked) — only with verified lockpicking.
            bool picked = template && instance!.Locked && instance.Script.LockpickModifier != null;
            int originalFlags = source.Source.Header.Flags, originalOpen = Baseline(source).OpenFlags;
            bool changed = value.Flags != originalFlags || value.OpenFlags != originalOpen;
            bool initialGate = _initialGateKey == value.Key && allowInitialGateChanges;
            bool templeExit = _templeExitKey == value.Key && allowTempleExitChanges;
            bool poweredDoor = _poweredDoorKey == value.Key;
            if (changed && source.Scripted && !adapted && !initialGate && !templeExit && !template && !poweredDoor
                || ((value.Flags ^ originalFlags) & ~OpenDoorMask) != 0
                || ((value.OpenFlags ^ originalOpen) & ~(adapted || picked || poweredDoor ? 1 | Locked | Jammed : initialGate && allowInitialGateLock ? 1 | Locked : 1)) != 0
                || picked && (value.OpenFlags & (Locked | Jammed)) == Jammed)
                throw new InvalidDataException("Checkpoint attempts an unsupported door-state change.");
            if (changed && (!adapted && !picked && !poweredDoor && (originalOpen & Locked) != 0
                || (originalFlags & (HexNavigation.Hidden | HexNavigation.Multihex)) != 0
                || ((source.Source.Header.Fid >> 24) & 15) != 2))
                throw new InvalidDataException("Checkpoint modifies an unavailable door.");
            if (changed && value.Flags != ((value.OpenFlags & 1) != 0 ? originalFlags | OpenDoorMask : originalFlags & ~OpenDoorMask))
                throw new InvalidDataException("Checkpoint door geometry flags are inconsistent.");
            restored.Add(value.Key, source with { Flags = value.Flags, OpenFlags = value.OpenFlags });
        }
        if (_temple == null)
        {
            if (saved.TempleLocals != null || saved.Experience != 0) throw new InvalidDataException("Checkpoint grants XP to an unsupported script.");
        }
        else
        {
            DoorState door = restored[_temple.SourceKey];
            if (!TempleDoorAdapter.ValidCheckpoint(saved.TempleLocals, saved.Experience)
                || door.IsLocked != (saved.TempleLocals![0] == 0) || door.IsJammed && !door.IsLocked)
                throw new InvalidDataException("Checkpoint script locals, tranca or XP are inconsistent.");
            _temple.Restore(saved.TempleLocals!, saved.Experience);
        }
        _doors.Clear(); foreach (var pair in restored) _doors.Add(pair.Key, pair.Value);
        _revision++;
    }
    public void Reset()
    {
        _revision++;
        _temple?.Reset();
        _doors.Clear();
        foreach (MapObject obj in _roots.Where(o => (o.Header.Pid >> 24) == 2 && o.Subtype == 0))
            if (obj.State.TryGetValue("openFlags", out int open))
                _doors.Add(obj.Key, Baseline(new DoorState(obj, obj.Header.Flags, open,
                    obj.Header.Sid != -1 || obj.Header.ScriptIndex != -1 || _scriptedPrototypes.Contains(obj.Header.Pid))));
        EnterMap();
    }
    /// <summary>
    /// Installs the verified template doors of this MAP. map_enter_p_proc locks or unlocks them on every entry from their
    /// local variables, which only lockpicks and keys (not modeled) change: that state is the baseline of the door.
    /// </summary>
    internal void UseTemplateDoors(IReadOnlyDictionary<string, TemplateDoorInstance> templates)
    {
        if (templates.Keys.Any(key => !_doors.TryGetValue(key, out DoorState? door) || !door.Scripted || key == _temple?.SourceKey))
            throw new InvalidDataException("Template doors must be scripted doors of this MAP.");
        _templates = templates; Reset();
    }
    internal void UsePoweredDoor(string key, Func<bool> powered)
    {
        if (!_doors.TryGetValue(key, out var door) || !door.Scripted)
            throw new InvalidDataException("A powered door must be a scripted door of its MAP.");
        _poweredDoorKey = key; _doorPowered = powered;
        _doors[key] = Baseline(door);
    }
    // Lockpick_Door: success sets LVAR 0 = 1 and unlocks; the XP comes once (LVAR 5), and a door unlocks only once (relocking is
    // not modeled), so an unlocked door that map_enter locked is exactly the receipt of that XP. A critical failure jams the lock.
    /// <summary>A handled trap changed (noticed or spent): the instance follows the script's trap variable.</summary>
    internal void SetTemplateTrapArmed(string key, bool armed)
    {
        if (!_templates.TryGetValue(key, out TemplateDoorInstance? instance) || instance.TrapArmed == armed) return;
        var next = new Dictionary<string, TemplateDoorInstance>(_templates) { [key] = instance with { TrapArmed = armed } };
        _templates = next; _revision++;
    }
    /// <summary>start's obj_lock at a map load: the relocking template doors are locked again.</summary>
    internal void RelockOnLoad()
    {
        foreach (var (key, instance) in _templates)
            if (instance.Script.RelocksOnLoad && _doors.TryGetValue(key, out DoorState? door) && !door.IsLocked)
            { _doors[key] = door with { OpenFlags = door.OpenFlags | Locked }; _revision++; }
    }
    private static (DoorState, int) ApplyTemplatePick(DoorState door, TemplateDoorInstance template, SkillRollOutcome outcome) =>
        outcome is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess
            ? (door with { OpenFlags = door.OpenFlags & ~(Locked | Jammed) }, template.Script.LockpickExperience!.Value)
            : (outcome == SkillRollOutcome.CriticalFailure ? door with { OpenFlags = door.OpenFlags | Jammed } : door, 0);
    /// <summary>XP from template doors picked open (Lockpick_Door's give_exp_points), derived from their saved lock state.</summary>
    public int TemplateExperience => _templates.Where(p => !p.Value.Script.RelocksOnLoad && p.Value.Locked && _doors.TryGetValue(p.Key, out DoorState? door) && !door.IsLocked)
        .Sum(p => p.Value.Script.LockpickExperience ?? 0);
    private DoorState Baseline(DoorState source)
    {
        if (source.Source.Key == _poweredDoorKey) return source with { OpenFlags = source.Source.State["openFlags"] | Locked };
        return _templates.TryGetValue(source.Source.Key, out TemplateDoorInstance? template)
            ? source with { OpenFlags = template.Locked ? source.Source.State["openFlags"] | Locked : source.Source.State["openFlags"] & ~Locked }
            : source;
    }
    public void EnterMap()
    {
        if (_temple == null) return;
        _doors[_temple.SourceKey] = _temple.EnterMap(_doors[_temple.SourceKey]); _revision++;
    }
    /// <summary>Optional per-elevation presentation-driven solid 3D footprint hex blockers (e.g., multi-hex vehicles, crashed Vertibird, wall-snapped fixtures).</summary>
    public Func<int, IEnumerable<int>>? ExtraBlockedHexesAt { get; set; }
    public HexNavigation Navigation(int elevation) => NavigationCore(elevation, null);
    internal HexNavigation NavigationForNpc(int elevation, string actorKey) => NavigationCore(elevation, actorKey);
    private HexNavigation NavigationCore(int elevation, string? excludeActor) => new(
        _roots.Concat(AdditionalActors?.Invoke() ?? Array.Empty<MapObject>()).Select(o => ProjectObject?.Invoke(o) ?? o).Where(o => o.Key != excludeActor), elevation, obj =>
        IsSceneryReplaced?.Invoke(obj.Key) == true ? new(obj.Header.Flags | HexNavigation.Hidden, null)
            : Get(obj.Key) is DoorState state ? new(state.Flags, state.OpenFlags)
            : new(obj.Header.Flags, obj.State.TryGetValue("openFlags", out int open) ? open : null),
        excludeActor == null ? ExitTraversalPolicy.StopAtExits : ExitTraversalPolicy.ContinueAcrossExits,
        HazardHexesAt?.Invoke(elevation),
        ExtraBlockedHexesAt?.Invoke(elevation));

    public DoorUseStatus CanToggle(string key, int actorHex, int elevation, bool moving)
        => CanInteract(key, actorHex, elevation, moving, false);
    public DoorUseStatus CanLockpick(string key, int actorHex, int elevation, bool moving)
        => CanInteract(key, actorHex, elevation, moving, true);

    /// <summary>
    /// Fast O(1) availability check matching the non-navigation guards of <see cref="CanToggle"/>
    /// (true iff CanToggle would NOT return NoDoor, Unavailable, or Inconsistent). Avoids rebuilding
    /// a 40,000-hex <see cref="HexNavigation"/> grid per door during ALT highlighting or hover checks.
    /// </summary>
    public bool IsAvailableDoor(string key, int elevation)
    {
        if (ProjectDoor?.Invoke(key) != null) return true;
        if (!_doors.TryGetValue(key, out DoorState? door)) return false;
        ObjectHeader h = door.Source.Header;
        if (!HexNavigation.Valid(h.Tile) || h.Elevation != elevation
            || ((h.Fid >> 24) & 15) != 2 || (door.Flags & (HexNavigation.Hidden | HexNavigation.Multihex)) != 0)
            return false;
        return door.IsOpen == ((door.Flags & HexNavigation.NoBlock) != 0);
    }

    private DoorUseStatus CanInteract(string key, int actorHex, int elevation, bool moving, bool lockpick)
    {
        if (ProjectDoor?.Invoke(key) != null) return DoorUseStatus.ScriptRequired;
        if (!_doors.TryGetValue(key, out DoorState? door)) return DoorUseStatus.NoDoor;
        ObjectHeader h = door.Source.Header;
        if (!HexNavigation.Valid(h.Tile) || !HexNavigation.Valid(actorHex) || h.Elevation != elevation
            || ((h.Fid >> 24) & 15) != 2 || (door.Flags & (HexNavigation.Hidden | HexNavigation.Multihex)) != 0)
            return DoorUseStatus.Unavailable;
        bool poweredDoor = key == _poweredDoorKey;
        if (poweredDoor)
        {
            if (moving || _resolving) return DoorUseStatus.Busy;
            if (FalloutGrid.Distance(actorHex, h.Tile) != 1) return DoorUseStatus.TooFar;
            if (_doorPowered?.Invoke() != true) return DoorUseStatus.Unpowered;
            if (lockpick && door.IsJammed) return DoorUseStatus.Jammed;
            if (lockpick || door.IsLocked) return DoorUseStatus.ElectronicLock;
        }
        bool adapted = _temple?.SourceKey == key;
        // A template door with its trap off behaves as the engine's default use (use_p_proc only refuses it when locked).
        // KLA-001 slice 38: one whose armed trap the world handles (TrapUse) is usable too: use_p_proc rolls Traps first.
        bool handledTrap = _templates.TryGetValue(key, out TemplateDoorInstance? instance) && instance.TrapArmed
            && instance.Script.NoticeVariable != null && TrapUse != null;
        bool template = instance != null && (!instance.TrapArmed || handledTrap);
        // Lockpick on a template door: only unlocking (use_skill_on_p_proc → Unlock_Lock), and only for the verified RPU procedures.
        bool templatePick = template && instance!.Script.LockpickModifier != null && door.IsLocked;
        if (lockpick && !adapted && !templatePick || door.Scripted && !adapted && !template && !poweredDoor && key != _initialGateKey
            && !(key == _templeExitKey && AllowTempleExitUse?.Invoke(key) == true) || adapted && !_temple!.TrapInactive)
            return DoorUseStatus.ScriptRequired;
        if (door.IsOpen != ((door.Flags & HexNavigation.NoBlock) != 0)) return DoorUseStatus.Inconsistent;
        if (lockpick && door.IsJammed) return DoorUseStatus.Jammed;
        if (!lockpick && door.IsLocked && !handledTrap) return DoorUseStatus.Locked;
        if (moving || _resolving) return DoorUseStatus.Busy;
        HexNavigation navigation = Navigation(elevation);
        if (navigation.IsExit(actorHex)) return DoorUseStatus.AtExit;
        if (!lockpick && door.IsOpen && (actorHex == h.Tile || navigation.BlockersAt(h.Tile).Count != 0)) return DoorUseStatus.Occupied;
        if (actorHex == h.Tile || !Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(actorHex, d) == h.Tile)) return DoorUseStatus.TooFar;
        return DoorUseStatus.Ready;
    }
    public DoorUseStatus Toggle(string key, int actorHex, int elevation, bool moving)
    {
        DoorUseStatus status = CanToggle(key, actorHex, elevation, moving);
        if (status != DoorUseStatus.Ready) return status;
        // KLA-001 slice 38: an armed, handled trap: use_p_proc's Traps roll happens instead of the use.
        if (_templates.TryGetValue(key, out TemplateDoorInstance? trapped) && trapped.TrapArmed && trapped.Script.NoticeVariable != null && TrapUse != null)
            return TrapUse(key);
        DoorState door = _doors[key]; bool open = !door.IsOpen;
        int openFlags = key == _poweredDoorKey ? door.OpenFlags & ~Jammed : door.OpenFlags;
        _doors[key] = door with { Flags = open ? door.Flags | OpenDoorMask : door.Flags & ~OpenDoorMask,
            OpenFlags = open ? openFlags | 1 : openFlags & ~1 };
        _revision++;
        return DoorUseStatus.Ready;
    }
    /// <summary>
    /// CE _object_move → _obj_use_door for a critter walking through a closed, unlocked door on its path (canUseDoor already
    /// let the path in): the door's use_p_proc runs with the critter as source_obj and, unless it overrides, the engine opens
    /// the door, which stays open (no auto-close in animation.cc). Only doors whose use the remake knows are opened: an
    /// unscripted door, or a template door with its trap off, whose use_p_proc falls to the engine's default use when unlocked
    /// (<see cref="TemplateDoorProfile"/>). Every other scripted door (an armed trap rolls Traps for the source, the Temple
    /// and powered doors, the initial gate) is refused.
    /// </summary>
    public bool CritterCanOpen(string key)
    {
        if (ProjectDoor?.Invoke(key) != null || !_doors.TryGetValue(key, out DoorState? door) || door.IsOpen || door.IsLocked
            || door.IsOpen != ((door.Flags & HexNavigation.NoBlock) != 0) || ((door.Source.Header.Fid >> 24) & 15) != 2
            || (door.Flags & (HexNavigation.Hidden | HexNavigation.Multihex)) != 0
            || key == _temple?.SourceKey || key == _poweredDoorKey || key == _initialGateKey || key == _templeExitKey) return false;
        return !door.Scripted || _templates.TryGetValue(key, out TemplateDoorInstance? template) && !template.TrapArmed;
    }

    /// <summary>Opens a door a walking critter passes (<see cref="CritterCanOpen"/>); false, and nothing changes, otherwise.</summary>
    internal bool OpenForCritter(string key)
    {
        if (!CritterCanOpen(key)) return false;
        DoorState door = _doors[key];
        _doors[key] = door with { Flags = door.Flags | OpenDoorMask, OpenFlags = door.OpenFlags | 1 };
        _revision++;
        return true;
    }

    public LockpickResult UseLockpick(string key, int actorHex, int elevation, bool moving,
        Func<LockpickRequest, SkillRollOutcome> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        DoorUseStatus status = CanInteract(key, actorHex, elevation, moving, true);
        if (status != DoorUseStatus.Ready) return new LockpickResult(status);
        long revision = _revision;
        SkillRollOutcome outcome;
        TemplateDoorInstance? template = _temple?.SourceKey == key ? null : _templates[key];
        _resolving = true;
        try { outcome = resolve(template == null ? _temple!.Request : new LockpickRequest(key, 9, template.Script.LockpickModifier!.Value, LockpickAction.Unlock)); }
        finally { _resolving = false; }
        if (_revision != revision) return new LockpickResult(DoorUseStatus.StateChanged);
        if (!Enum.IsDefined(outcome)) throw new ArgumentOutOfRangeException(nameof(resolve), "Unknown roll outcome.");
        (DoorState state, int award) = template == null ? _temple!.Apply(_doors[key], outcome) : ApplyTemplatePick(_doors[key], template, outcome);
        _doors[key] = state; _revision++;
        // KLA-001 slice 38: a relocking door's pick XP comes once, from its script locals: the world applies it.
        if (template is { Script.RelocksOnLoad: true })
            return new LockpickResult(DoorUseStatus.Ready, outcome, award > 0 ? PickAward?.Invoke(key, award) ?? 0 : 0);
        if (award > 0) ExperienceGained?.Invoke(award);
        return new LockpickResult(DoorUseStatus.Ready, outcome, award);
    }
}
