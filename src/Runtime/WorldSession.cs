using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record WorldArea(MapDocument Map, DoorSession Doors, TempleTravel Travel, ItemTransferSession Items, ScenerySession Scenery);
public sealed record WorldItemUse(int SourceMap, ItemUseAllocation Allocation);
public enum ExplosiveCommitStatus { Ready, InvalidPlan, StalePlan, Busy, NoItem, Unsupported, Unavailable, AtExit, Duplicate, LimitReached }
public sealed record ExplosiveCommitResult(ExplosiveCommitStatus Status, WorldItemUse? Use = null);
public sealed record UseTimeAdvance(int AppliedTicks, int UnusedTicks, WorldItemUse[] Due);

/// <summary>Cached area sessions with transactional destination validation; no general map scripts.</summary>
public sealed partial class WorldSession
{
    private readonly Func<int, MapDocument> _load;
    private readonly HashSet<int> _allowed;
    private readonly Dictionary<int, WorldArea> _areas = new();
    private readonly Dictionary<(int Map, int Elevation), HashSet<int>> _extraBlockedHexes = new();
    private readonly Dictionary<(int Map, string Key), CritterOverride> _authoredCritterOverrides = new();
    /// <summary>Registers or clears Layer-2 authored spawn/facing overrides for existing MAP critters on a map.</summary>
    public void SetAuthoredCritterOverrides(int map, IReadOnlyDictionary<string, CritterOverride>? overrides)
    {
        foreach (var k in _authoredCritterOverrides.Keys.Where(k => k.Map == map).ToArray())
            _authoredCritterOverrides.Remove(k);
        if (overrides == null || overrides.Count == 0) return;
        foreach (var (key, ov) in overrides)
        {
            if (string.IsNullOrWhiteSpace(key) || ov == null) continue;
            if (ov.SpawnHex is int h && !HexNavigation.Valid(h)) continue;
            if (ov.Facing is int f && (f < 0 || f > 5)) continue;
            _authoredCritterOverrides[(map, key)] = ov;
        }
    }
    public bool HasAuthoredCritterOverrides(int map) => _authoredCritterOverrides.Keys.Any(k => k.Map == map);
    private MapObject ProjectAuthoredCritter(int map, MapObject source)
    {
        if (_authoredCritterOverrides.Count == 0 || (source.Header.Pid >> 24) != 1) return source;
        if (!_authoredCritterOverrides.TryGetValue((map, source.Key), out CritterOverride? ov)) return source;
        int tile = ov.SpawnHex ?? source.Header.Tile;
        int rot = ov.Facing ?? source.Header.Rotation;
        int flags = ov.Hidden ? (source.Header.Flags | HexNavigation.Hidden) : source.Header.Flags;
        if (tile == source.Header.Tile && rot == source.Header.Rotation && flags == source.Header.Flags) return source;
        return source with { Header = source.Header with { Tile = tile, Rotation = rot, Flags = flags } };
    }
    /// <summary>Registers or clears presentation-derived 3D prop footprint hex blockers for a map elevation.</summary>
    public void SetExtraBlockedHexes(int map, int elevation, IReadOnlyCollection<int>? hexes)
    {
        var key = (map, elevation);
        if (hexes == null || hexes.Count == 0) _extraBlockedHexes.Remove(key);
        else _extraBlockedHexes[key] = new HashSet<int>(hexes);
    }
    private IEnumerable<int> ExtraBlockedHexes(int map, int elevation) =>
        _extraBlockedHexes.TryGetValue((map, elevation), out HashSet<int>? set) ? set : Array.Empty<int>();
    public Guid SessionToken { get; } = Guid.NewGuid();
    public int InitialMap { get; }
    public int CurrentMap { get; private set; }
    public WorldArea Current => _areas[CurrentMap];
    public ActorLocation Location => Current.Travel.Location;
    public int Experience => BaseExperience + _swiftExperience;
    // Every XP source but Swift Learner's share.
    private int BaseExperience => _areas.Values.Sum(a => (a.Doors.TempleDoor?.Experience ?? 0) + a.Doors.TemplateExperience) + (_arroyoReward?.Experience ?? 0) + _combatExperience + _perks.Experience + _medicalExperience + TrapExperience + QuestExperience + _scriptExperience + ToxicElevatorExperience;
    public IReadOnlyList<WorldArea> Areas => _areas.OrderBy(p => p.Key).Select(p => p.Value).ToArray();
    public CarriedItem[] Carried => Areas.SelectMany(a => a.Items.Carried).ToArray();
    public WorldItemUse[] ItemUses => Areas.SelectMany(a => a.Items.CaptureUses().Select(u => new WorldItemUse(a.Map.Prefix.Header.MapIndex, u))).ToArray();
    public WorldItemUse[] DueItemUses => ItemUses.Where(u => u.Allocation.Phase == ItemUsePhase.Placed && u.Allocation.RemainingTicks == 0).ToArray();
    public long CarriedCount => Carried.Sum(i => (long)i.Quantity);
    public int CarryCapacity => Sheet.CarryWeight;
    /// <summary>Who plays: a premade, a created character or the neutral test profile of earlier milestones.</summary>
    public PlayerCharacter Character { get; private set; } = PlayerCharacter.Neutral;
    public SavedCameronDialogue CameronState { get; private set; } = new();
    public void SetCameronDialogue(SavedCameronDialogue? state) => CameronState = state ?? new SavedCameronDialogue();
    private readonly Func<string, CharacterFile>? _premade;
    // data/ai.txt packets; without them creatures keep the provisional melee behavior.
    private readonly IReadOnlyDictionary<int, AiPacket>? _aiPackets;
    /// <summary>New game with this character: the whole world returns to its start. Reset keeps the character.</summary>
    public void StartNewGame(PlayerCharacter character)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (character.Kind == CharacterKind.Draft) throw new ArgumentException("An unfinished character cannot start a game.", nameof(character));
        Reset(); Character = character;
    }
    /// <summary>One unit's weight (CE itemGetWeight); a weapon's loaded rounds weigh as the boxes they would fill.</summary>
    public long? UnitWeight(int sourceMap, MapObject item)
    {
        if (InventoryPrototype(sourceMap, item) is not Prototype prototype) return null;
        if (prototype is not { Type: 0, Subtype: WeaponPrototypeData.Subtype }) return CarryWeight.UnitWeight(prototype, item);
        var load = WeaponLoad(sourceMap, item);
        return CarryWeight.UnitWeight(prototype, item, load, load.Rounds > 0 ? ItemPrototype(sourceMap, load.AmmoPid) : null);
    }
    public long? CarriedWeight => CarryWeight.Total(Carried.Select(item => (UnitWeight(item.Map, item.Source), item.Quantity)));
    public ItemTakeStatus CanTakeItem(string ownerKey, string itemKey, int quantity, bool moving)
    {
        if (IsMerchantCorpseGood(ownerKey, itemKey)) return CanTakeMerchantGoods(ownerKey, itemKey, quantity, moving);
        if (StoredAt(ownerKey, itemKey) != null) return CanRetrieveStored(ownerKey, itemKey, quantity, moving);
        ItemTakeStatus status = Current.Items.CanTake(ownerKey, itemKey, quantity, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (status != ItemTakeStatus.Ready) return status;
        MapObject source = Current.Items.Contents(ownerKey).Single(i => i.Source.Key == itemKey).Source;
        long? unit = UnitWeight(CurrentMap, source), carried = CarriedWeight;
        if (!unit.HasValue || !carried.HasValue) return ItemTakeStatus.WeightUnavailable;
        // Source quantities/base weights are signed int32; the product fits int64.
        return carried.Value > CarryCapacity || unit.Value * quantity > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }
    public ItemTakeStatus TakeItem(string ownerKey, string itemKey, int quantity, bool moving)
    {
        if (IsMerchantCorpseGood(ownerKey, itemKey))
        {
            ItemTakeStatus corpse = CanTakeMerchantGoods(ownerKey, itemKey, quantity, moving);
            if (corpse == ItemTakeStatus.Ready) TakeMerchantGoods(ownerKey, itemKey, quantity);
            return corpse;
        }
        ItemTakeStatus status = CanTakeItem(ownerKey, itemKey, quantity, moving);
        if (status != ItemTakeStatus.Ready) return status;
        if (StoredAt(ownerKey, itemKey) is { } stored)
        {
            stored.Area.Items.Retrieve(stored.Row, quantity);
            StoredAmmoTaken(stored.Area.Map.Prefix.Header.MapIndex, stored.Row, itemKey);
            return ItemTakeStatus.Ready;
        }
        status = Current.Items.Take(ownerKey, itemKey, quantity, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (status == ItemTakeStatus.Ready) AmmoTaken(CurrentMap, ownerKey, Current.Items.Carried.Single(c => c.Source.Key == itemKey).Source, quantity);
        return status;
    }
    public ItemTakeStatus CanTakeAllItems(string ownerKey, bool moving)
    {
        if (Current.Items.HasMerchantCorpseStock(ownerKey)) return CanTakeAllFromMerchant(ownerKey, moving);
        if (HasStoredIn(ownerKey)) return CanTakeAllWithStorage(ownerKey, moving);
        ItemTakeStatus status = Current.Items.CanTakeAll(ownerKey, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (status != ItemTakeStatus.Ready) return status;
        long? carried = CarriedWeight;
        long? additional = CarryWeight.Total(Current.Items.Contents(ownerKey).Where(i => i.Quantity > 0)
            .Select(i => (UnitWeight(CurrentMap, i.Source), i.Quantity)));
        if (!carried.HasValue || !additional.HasValue) return ItemTakeStatus.WeightUnavailable;
        return carried.Value > CarryCapacity || additional.Value > CarryCapacity - carried.Value ? ItemTakeStatus.OverCapacity : ItemTakeStatus.Ready;
    }
    public ItemTakeStatus TakeAllItems(string ownerKey, bool moving)
    {
        if (Current.Items.HasMerchantCorpseStock(ownerKey)) return TakeAllFromMerchant(ownerKey, moving);
        if (HasStoredIn(ownerKey)) return TakeAllWithStorage(ownerKey, moving);
        ItemTakeStatus status = CanTakeAllItems(ownerKey, moving);
        if (status != ItemTakeStatus.Ready) return status;
        var taken = Current.Items.Contents(ownerKey).Where(i => i.Quantity > 0).Select(i => (i.Source, i.Quantity)).ToArray();
        status = Current.Items.TakeAll(ownerKey, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (status == ItemTakeStatus.Ready) foreach (var (source, quantity) in taken) AmmoTaken(CurrentMap, ownerKey, source, quantity);
        return status;
    }
    public ItemTakeStatus CanReturnItem(int sourceMap, string ownerKey, string itemKey, int quantity, bool moving) => sourceMap == CurrentMap
        ? Current.Items.CanReturn(ownerKey, itemKey, quantity, Location, Current.Doors.Navigation(Location.Elevation), moving) : ItemTakeStatus.Unavailable;
    public ItemTakeStatus CanReturnAllItems(int sourceMap, string ownerKey, bool moving) => sourceMap == CurrentMap
        ? Current.Items.CanReturnAll(ownerKey, Location, Current.Doors.Navigation(Location.Elevation), moving) : ItemTakeStatus.Unavailable;
    public ItemTakeStatus ReturnAllItems(int sourceMap, string ownerKey, bool moving)
    {
        ItemTakeStatus status = CanReturnAllItems(sourceMap, ownerKey, moving);
        if (status != ItemTakeStatus.Ready) return status;
        // Ammunition first hands its partial box over; a box the merge leaves empty is used up, and what is left goes back.
        foreach (CarriedItem item in Current.Items.Carried.Where(c => c.OwnerKey == ownerKey).ToArray())
            AmmoReturning(CurrentMap, ownerKey, item.Source, item.Quantity);
        return Current.Items.Carried.Any(c => c.OwnerKey == ownerKey)
            ? Current.Items.ReturnAll(ownerKey, Location, Current.Doors.Navigation(Location.Elevation), moving) : ItemTakeStatus.Ready;
    }
    public ItemTakeStatus ReturnItem(int sourceMap, string ownerKey, string itemKey, int quantity, bool moving)
    {
        ItemTakeStatus status = CanReturnItem(sourceMap, ownerKey, itemKey, quantity, moving);
        if (status != ItemTakeStatus.Ready) return status;
        MapObject source = Current.Items.Carried.Single(c => c.OwnerKey == ownerKey && c.Source.Key == itemKey).Source;
        int going = AmmoReturning(CurrentMap, ownerKey, source, quantity);
        return going == 0 ? ItemTakeStatus.Ready : Current.Items.Return(ownerKey, itemKey, going, Location, Current.Doors.Navigation(Location.Elevation), moving);
    }
    /// <summary>Resolves the explosive from a placed or consumed allocation's original inventory source.</summary>
    public ExplosiveProfile? ProfileForExplosive(WorldItemUse use) => _areas.TryGetValue(use.SourceMap, out WorldArea? area)
        ? area.Items.ProfileForUse(use.Allocation) : null;

    public ExplosiveCommitResult CommitExplosiveUse(ExplosiveUsePlan? plan, bool moving)
    {
        ExplosiveProfile? proposedProfile = ItemUseProfile.ForPid(plan?.Source?.Source?.Header.Pid ?? -1);
        if (plan == null || proposedProfile == null || plan.Id == Guid.Empty || plan.Quantity != 1 || plan.ActivePid != proposedProfile.ActivePid
            || plan.MinimumDamage != proposedProfile.MinimumDamage || plan.MaximumDamage != proposedProfile.MaximumDamage
            || plan.SceneryRadius != proposedProfile.SceneryRadius || !ItemUseProfile.ValidSchedule(plan.Schedule))
            return new(ExplosiveCommitStatus.InvalidPlan);
        if (plan.SessionToken != SessionToken || plan.Placement != Location) return new(ExplosiveCommitStatus.StalePlan);
        if (moving) return new(ExplosiveCommitStatus.Busy);
        if (!_areas.TryGetValue(plan.Source.Map, out WorldArea? source)) return new(ExplosiveCommitStatus.NoItem);
        if (source.Items.Revision != plan.SourceRevision) return new(ExplosiveCommitStatus.StalePlan);
        if (ItemUses.Any(u => u.Allocation.Id == plan.Id)) return new(ExplosiveCommitStatus.Duplicate);
        CarriedItem? item = source.Items.Carried.SingleOrDefault(i => i.OwnerKey == plan.Source.OwnerKey && i.Source.Key == plan.Source.Source.Key);
        if (item == null) return new(ExplosiveCommitStatus.NoItem);
        if (item.Quantity != plan.Source.Quantity) return new(ExplosiveCommitStatus.StalePlan);
        ExplosiveProfile? sourceProfile = ItemUseProfile.For(source.Map.Prototypes.SingleOrDefault(p => p.Pid == item.Source.Header.Pid));
        if (sourceProfile == null) return new(ExplosiveCommitStatus.Unsupported);
        if (sourceProfile != proposedProfile) return new(ExplosiveCommitStatus.InvalidPlan);
        if (!Current.Travel.CanArrive(Location)) return new(ExplosiveCommitStatus.Unavailable);
        if (Current.Doors.Navigation(Location.Elevation).IsExit(Location.Hex)) return new(ExplosiveCommitStatus.AtExit);
        var allocation = new ItemUseAllocation(plan.Id, item.OwnerKey, item.Source.Key, 1, ItemUsePhase.Placed, Location, plan.Schedule, plan.Schedule.DelayTicks);
        ItemUseStatus result = source.Items.Place(allocation);
        return result switch
        {
            ItemUseStatus.Ready => new(ExplosiveCommitStatus.Ready, new(item.Map, allocation)),
            ItemUseStatus.Empty or ItemUseStatus.NoItem => new(ExplosiveCommitStatus.NoItem),
            ItemUseStatus.Unsupported => new(ExplosiveCommitStatus.Unsupported),
            ItemUseStatus.Duplicate => new(ExplosiveCommitStatus.Duplicate),
            ItemUseStatus.LimitReached => new(ExplosiveCommitStatus.LimitReached),
            _ => new(ExplosiveCommitStatus.InvalidPlan)
        };
    }
    // Explicit logical ticks only. Frame time, map departure and damage are not wired to this clock.
    public UseTimeAdvance AdvanceUseTime(int ticks)
    {
        if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
        int untilNext = ItemUses.Where(u => u.Allocation.Phase == ItemUsePhase.Placed).Select(u => u.Allocation.RemainingTicks).DefaultIfEmpty(int.MaxValue).Min();
        int applied = Math.Min(ticks, untilNext);
        foreach (WorldArea area in Areas) area.Items.AdvanceUseTime(applied);
        return new(applied, ticks - applied, DueItemUses);
    }
    internal ItemUseStatus CompleteDueUse(Guid id)
    {
        WorldItemUse? use = ItemUses.SingleOrDefault(u => u.Allocation.Id == id);
        if (use == null) return ItemUseStatus.NoItem;
        if (use.Allocation.Phase != ItemUsePhase.Placed) return ItemUseStatus.Empty;
        if (use.Allocation.RemainingTicks != 0) return ItemUseStatus.InvalidState;
        ExplosiveProfile? profile = ProfileForExplosive(use);
        ItemUseStatus result = _areas[use.SourceMap].Items.Consume(id);
        if (result == ItemUseStatus.Ready && profile != null) StartRatCollapse(use, profile);
        return result;
    }
    private readonly Func<MapDocument, ArroyoElderStateProfile>? _elderProfile;
    private readonly Func<MapDocument, ArroyoElderQuestProfile>? _elderQuestProfile;
    private readonly Func<MapDocument, TempleTrapProfile>? _trapProfile;
    private ElderDetachedProjection? _elderDialogue;
    private ElderDetachedProjection? _elderRepeatDialogue;
    private ElderQuestProjection? _elderQuestDialogue;
    private ElderQuestProjection? _elderQuestRepeatDialogue;
    public ElderDetachedProjection? ElderDialogue => _elderDialogue == null ? null : new ArroyoElderStateProfile().Validate(_elderDialogue);
    public ElderDetachedProjection? ElderRepeatDialogue => _elderDialogue == null || _elderRepeatDialogue == null ? null : new ArroyoElderStateProfile().ValidateRepeat(_elderDialogue, _elderRepeatDialogue);
    public ElderDetachedProjection? ElderState => ElderRepeatDialogue ?? ElderDialogue;
    private bool ElderQuestIsRpu => _areas.TryGetValue(4, out var village) && village.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash;
    public ElderQuestProjection? ElderQuestDialogue => _elderQuestDialogue == null ? null : new ArroyoElderQuestProfile(ElderQuestIsRpu).ValidateFirst(_elderQuestDialogue);
    public ElderQuestProjection? ElderQuestRepeatDialogue => _elderQuestDialogue == null || _elderQuestRepeatDialogue == null ? null : new ArroyoElderQuestProfile(ElderQuestIsRpu).ValidateRepeat(_elderQuestDialogue, _elderQuestRepeatDialogue);
    public ElderQuestProjection? ElderQuestState => ElderQuestRepeatDialogue ?? ElderQuestDialogue;
    public int VicKnown => ElderQuestState?.VicKnown ?? 0;
    public bool ElderQuestGranted => ElderQuestState?.QuestGranted ?? false;
    public int ElderCapsTransferred => ElderQuestState?.CapsTransferred ?? 0;
    public int ElderFlaskGranted => ElderQuestState?.FlaskGranted ?? 0;
    public SavedElderState? SavedElder => _elderQuestDialogue != null
        ? SavedElderState.FromQuestProjection(_elderQuestDialogue, _elderQuestRepeatDialogue)
        : _elderDialogue == null ? null : SavedElderState.FromProjection(_elderDialogue, _elderRepeatDialogue);
    public int TalkedToElder => _elderQuestDialogue != null
        ? (_elderQuestRepeatDialogue ?? _elderQuestDialogue).Global(ArroyoElderQuestProfile.TalkedToElderGlobal)
        : _elderDialogue == null ? 0 : (_elderRepeatDialogue ?? _elderDialogue).Global(ArroyoElderStateProfile.TalkedToElderGlobal);
    private void VerifyElderDialoguePosition()
    {
        if (CurrentMap != 4 || Location.Elevation != 0)
            throw new InvalidDataException("Elder dialogue requires map 4 at elevation 0.");
        var source = ArroyoElderSource.Match(Current.Map)
            ?? throw new InvalidDataException("Original Arroyo elder actor is unavailable on the current map.");
        if (_defeated.ContainsKey((4, source.Key))) throw new InvalidDataException("The Arroyo elder is dead.");
        if (FalloutGrid.Distance(Location.Hex, source.Header.Tile) != 1 || !Current.Travel.CanArrive(Location)
            || Current.Doors.Navigation(0).IsExit(Location.Hex))
            throw new InvalidDataException("Player must stand on a walkable non-exit hex adjacent to the Arroyo elder.");
        bool isRpu = Current.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash;
        if (_arroyoGlobals != new ArroyoRewardProfile(isRpu).EntryGlobals()
            || _arroyoReward is not { Experience: ArroyoRewardProfile.BaseExperience })
            throw new InvalidDataException("Elder dialogue requires verified neutral Arroyo entry globals.");
    }
    private ArroyoElderStateProfile ResolveElderProfile()
    {
        VerifyElderDialoguePosition();
        return _elderProfile != null ? _elderProfile(Current.Map) : new ArroyoElderStateProfile(Current.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash);
    }
    private ArroyoElderQuestProfile ResolveElderQuestProfile()
    {
        VerifyElderDialoguePosition();
        return _elderQuestProfile != null ? _elderQuestProfile(Current.Map) : new ArroyoElderQuestProfile(Current.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash);
    }
    public ElderDetachedProjection CommitElderDialogue(ElderDetachedProjection projection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
        => CommitElderDialogue(null, projection, moving, sessionToken, templeToken);
    public ElderDetachedProjection CommitElderDialogue(IEnumerable<int> choices, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderDialogue != null || _elderQuestDialogue != null) throw new InvalidDataException("Elder dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var profile = ResolveElderProfile();
        return CommitElderDialogue(profile, profile.Project(choices), moving, sessionToken, templeToken);
    }
    public ElderDetachedProjection CommitElderDialogue(ArroyoElderStateProfile? profile, ElderDetachedProjection projection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderDialogue != null || _elderQuestDialogue != null) throw new InvalidDataException("Elder dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var activeProfile = ResolveElderProfile();
        if (profile != null && profile.Fingerprint != activeProfile.Fingerprint)
            throw new InvalidDataException("Elder dialogue profile mismatch.");
        var validated = activeProfile.Validate(projection);
        _elderDialogue = validated;
        TempleRevision++;
        return activeProfile.Validate(validated);
    }
    public ElderDetachedProjection CommitElderRepeatDialogue(ElderDetachedProjection repeatProjection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
        => CommitElderRepeatDialogue(null, repeatProjection, moving, sessionToken, templeToken);
    public ElderDetachedProjection CommitElderRepeatDialogue(IEnumerable<int> repeatChoices, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderDialogue == null) throw new InvalidDataException("Elder repeat dialogue requires a committed first dialogue.");
        if (_elderRepeatDialogue != null) throw new InvalidDataException("Elder repeat dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var profile = ResolveElderProfile();
        return CommitElderRepeatDialogue(profile, profile.ProjectRepeat(_elderDialogue, repeatChoices), moving, sessionToken, templeToken);
    }
    public ElderDetachedProjection CommitElderRepeatDialogue(ArroyoElderStateProfile? profile, ElderDetachedProjection repeatProjection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderDialogue == null) throw new InvalidDataException("Elder repeat dialogue requires a committed first dialogue.");
        if (_elderRepeatDialogue != null) throw new InvalidDataException("Elder repeat dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var activeProfile = ResolveElderProfile();
        if (profile != null && profile.Fingerprint != activeProfile.Fingerprint)
            throw new InvalidDataException("Elder dialogue profile mismatch.");
        var validated = activeProfile.ValidateRepeat(_elderDialogue, repeatProjection);
        _elderRepeatDialogue = validated;
        TempleRevision++;
        return activeProfile.ValidateRepeat(_elderDialogue, validated);
    }
    public ElderQuestProjection CommitElderQuestDialogue(ElderQuestProjection projection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
        => CommitElderQuestDialogue(null, projection, moving, sessionToken, templeToken);
    public ElderQuestProjection CommitElderQuestDialogue(IEnumerable<int> choices, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderDialogue != null || _elderQuestDialogue != null) throw new InvalidDataException("Elder dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var profile = ResolveElderQuestProfile();
        return CommitElderQuestDialogue(profile, profile.ProjectFirst(choices), moving, sessionToken, templeToken);
    }
    public ElderQuestProjection CommitElderQuestDialogue(ArroyoElderQuestProfile? profile, ElderQuestProjection projection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderDialogue != null || _elderQuestDialogue != null) throw new InvalidDataException("Elder dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var activeProfile = ResolveElderQuestProfile();
        if (profile != null && profile.Fingerprint != activeProfile.Fingerprint)
            throw new InvalidDataException("Elder quest dialogue profile mismatch.");
        var validated = activeProfile.ValidateFirst(projection);
        if (validated.QuestGranted) DeliverElderItems(activeProfile);
        _elderQuestDialogue = validated;
        TempleRevision++;
        return activeProfile.ValidateFirst(validated);
    }
    public ElderQuestProjection CommitElderQuestRepeatDialogue(ElderQuestProjection repeatProjection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
        => CommitElderQuestRepeatDialogue(null, repeatProjection, moving, sessionToken, templeToken);
    public ElderQuestProjection CommitElderQuestRepeatDialogue(IEnumerable<int> repeatChoices, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderQuestDialogue == null) throw new InvalidDataException("Elder repeat quest dialogue requires a committed first quest dialogue.");
        if (_elderQuestRepeatDialogue != null) throw new InvalidDataException("Elder repeat quest dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var profile = ResolveElderQuestProfile();
        return CommitElderQuestRepeatDialogue(profile, profile.ProjectRepeat(_elderQuestDialogue, repeatChoices), moving, sessionToken, templeToken);
    }
    public ElderQuestProjection CommitElderQuestRepeatDialogue(ArroyoElderQuestProfile? profile, ElderQuestProjection repeatProjection, bool moving = false, Guid? sessionToken = null, Guid? templeToken = null)
    {
        if (_elderQuestDialogue == null) throw new InvalidDataException("Elder repeat quest dialogue requires a committed first quest dialogue.");
        if (_elderQuestRepeatDialogue != null) throw new InvalidDataException("Elder repeat quest dialogue was already committed in this session.");
        if (sessionToken.HasValue && sessionToken.Value != SessionToken || templeToken.HasValue && templeToken.Value != TempleToken)
            throw new InvalidDataException("Elder dialogue commit token is stale.");
        if (moving) throw new InvalidDataException("Elder dialogue cannot be committed while moving.");
        var activeProfile = ResolveElderQuestProfile();
        if (profile != null && profile.Fingerprint != activeProfile.Fingerprint)
            throw new InvalidDataException("Elder quest dialogue profile mismatch.");
        var validated = activeProfile.ValidateRepeat(_elderQuestDialogue, repeatProjection);
        if (validated.QuestGranted && !_elderQuestDialogue.QuestGranted) DeliverElderItems(activeProfile);
        _elderQuestRepeatDialogue = validated;
        TempleRevision++;
        return activeProfile.ValidateRepeat(_elderQuestDialogue, validated);
    }
    public WorldSession(Func<int, MapDocument> load, IEnumerable<int> allowedMaps, int initialMap = 3, Func<int, Prototype>? runtimePrototype = null,
        Func<MapDocument, TempleNpcDepartureProfile>? templeProfile = null, Func<MapDocument,ArroyoRewardProfile>? arroyoProfile = null,
        Func<MapDocument, ArroyoElderStateProfile>? elderProfile = null,
        Func<string, CharacterFile>? premade = null, IReadOnlyDictionary<int, AiPacket>? aiPackets = null,
        Func<MapDocument, ArroyoElderQuestProfile>? elderQuestProfile = null, Func<MapDocument, TempleTrapProfile>? trapProfile = null,
        Func<MapDocument, ArroyoQuestProfile>? questProfile = null, Func<ScriptDialogueProfile>? scriptProfile = null,
        IReadOnlyDictionary<int, PartyMemberOptions>? partyMembers = null)
    {
        _trapProfile = trapProfile; _questProfile = questProfile; _scriptProfileSource = scriptProfile;
        _load = load; _premade = premade; _aiPackets = aiPackets; _partyMembers = partyMembers; _runtimePrototype = runtimePrototype; _templeProfile = templeProfile; _arroyoProfile = arroyoProfile; _elderProfile = elderProfile; _elderQuestProfile = elderQuestProfile; _allowed = allowedMaps.ToHashSet(); InitialMap = initialMap;
        if (!_allowed.Contains(initialMap)) throw new ArgumentException("Initial map must belong to the supported area profile.");
        EnsureArea(initialMap); CurrentMap = initialMap;
        _enteredMaps.Add(initialMap);
        TakeStartingInventory();
        RunKlamathRestock();
        EnterKlamathCanyon(); EnterKlamathFollowers();
        RunGrazingEnter(firstVisit: true);
    }
    private WorldArea EnsureArea(int id)
    {
        if (!_allowed.Contains(id)) throw new InvalidDataException("Destination lies outside the supported area profile.");
        if (_areas.TryGetValue(id, out WorldArea? area)) return area;
        MapDocument map = _load(id);
        if (map.Prefix.Header.MapIndex != id) throw new InvalidDataException("Loaded MAP ID does not match the requested destination.");
        DoorSession doors = DoorSession.FromMap(map, DoorSession.SupportsTempleDoorAdapter(map));
        var scenery = new ScenerySession(); doors.IsSceneryReplaced = scenery.Replaces;
        doors.ProjectObject = source => EffectiveObject(id, source); doors.ProjectDoor = key => TempleGate(id, key);
        if (id == PrologueWorldMap.Mall) doors.AdditionalActors = () => ExtraPartyActors(id);
        if (id == PrologueWorldMap.RatCaves) doors.AdditionalActors = () => _ratRubble;
        if (id == PrologueWorldMap.Downtown)
            doors.AdditionalActors = () => SmileyTownActor(id) is { } smiley ? new[] { smiley } : Array.Empty<MapObject>();
        doors.AllowTempleExitUse = key => id == 3 && CanUseTempleExit(key);
        doors.HazardHexesAt = elevation => ArmedTrapHexes(id, elevation);
        doors.ExtraBlockedHexesAt = elevation => ExtraBlockedHexes(id, elevation);
        // KLA-001: the door template only in Klamath. The prologue's matching doors (arcaves doorl100, arvillag ascrldr) keep
        // their consolidated handling (Temple adapters, refusal) and their checkpoint baseline.
        if (PrologueWorldMap.KlamathMaps.Contains(id) && ScriptProfile() is { } doorProfile) doors.UseTemplateDoors(doorProfile.TemplateDoors(map));
        if (id == PrologueWorldMap.Downtown) BindVicDoor(doors);
        if (id == KlamathElevatorProfile.Map) BindToxicElevator(map, doors);
        if (id == KlamathCanyon.Map) BindCanyonCorpses(map);
        if (id == PrologueWorldMap.Downtown) BindDowntownCorpses(map);
        if (id == PrologueWorldMap.Mall) BindMallCorpses(map);
        var items = new ItemTransferSession(map) { CorpseHex = key => _defeated.TryGetValue((id, key), out DefeatedCritter? dead) ? dead.Hex : CanyonCorpseHex(id, key) };
        InstallKlamathMerchants(map, items);
        if (id == KlamathDuntons.Map) BindTrespassStuff(map, items);
        items.Changed += ReleaseHands;
        doors.ExperienceGained += GainExperience;
        var travel = new TempleTravel(map, doors);
        if (SulikTravelMap(id)) travel.Walked = (player, _) => SulikWalked(player);
        if (id == PrologueWorldMap.ToxicCaves) travel.Walked = StepSmiley;
        area = new WorldArea(map, doors, travel, items, scenery);
        if (id == InitialMap)
        {
            InstallStartingInventory(area);
            InstallDebugArsenal(area);
        }
        _areas.Add(id, area); return area;
    }
    private bool UsesRealTempleToVillageCaveExit =>
        CurrentMap == 3
        && Current.Map.Source.Sha256 == TempleBarrierEffectProposal.MapHash
        && Current.Map.ObjectLayers.Sum(l => l.Objects.Length) >= 200;

    // Vanilla maps/arcaves.map points the Temple exit grid at arvillag hex 20517 (village center), whereas the
    // canonical cave exit (and RPU fix) spawns the Chosen One at hex 8895 rot 2 right outside the Temple exit cave.
    // Remap in runtime without mutating original .map bytes; synthetic unit fixtures (< 200 objects) stay untouched.
    private ActorLocation ResolveExternalDestination(ActorLocation raw) =>
        UsesRealTempleToVillageCaveExit && raw == new ActorLocation(4, 0, 20517, 0)
            ? new ActorLocation(4, 0, 8895, 2)
            : raw;

    public ExitOption InspectExit(bool moving) => InspectExitAt(Location.Elevation, Location.Hex, moving);

    /// <summary>
    /// Validates an exit grid at an explicit anchor hex (used both for the actor's current hex and when stepping onto
    /// any non-anchor hex covered by a multi-hex Fallout 2 exit grid strip).
    /// </summary>
    public ExitOption InspectExitAt(int elevation, int hex, bool moving)
    {
        if (moving) return new(ExitStatus.Busy);
        ExitOption option = Current.Travel.InspectExitAt(elevation, hex);
        if (option.Status != ExitStatus.ExternalMap) return option;
        try
        {
            ActorLocation destination = ResolveExternalDestination(option.Destination!);
            WorldArea area = EnsureArea(destination.Map);
            return area.Travel.CanArrive(destination)
                ? option with { Status = ExitStatus.Ready, Destination = destination }
                : option with { Status = ExitStatus.BlockedDestination, Destination = destination };
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException or ArgumentException)
        { return option with { Status = ExitStatus.UnavailableMap }; }
    }
    // Hover inspection never loads another area, enters scripts or changes any actor position.
    public ExitOption PreviewExitAt(int elevation, int hex)
    {
        ExitOption option = Current.Travel.InspectExitAt(elevation, hex);
        if (option.Status != ExitStatus.ExternalMap) return option;
        ActorLocation destination = ResolveExternalDestination(option.Destination!);
        option = option with { Destination = destination };
        if (!_allowed.Contains(destination.Map)) return option with { Status = ExitStatus.UnavailableMap };
        if (!_areas.TryGetValue(destination.Map, out WorldArea? area)) return option;
        return option with { Status = area.Travel.CanArrive(destination) ? ExitStatus.Ready : ExitStatus.BlockedDestination };
    }
    public ExitOption UseExit(bool moving) => UseExitAt(Location.Elevation, Location.Hex, moving);

    /// <summary>
    /// Executes an exit transition anchored at <paramref name="hex"/> on <paramref name="elevation"/>, allowing any
    /// hex inside a multi-hex Fallout 2 exit band to trigger immediate travel to its zone's validated destination.
    /// </summary>
    public ExitOption UseExitAt(int elevation, int hex, bool moving)
    {
        ExitOption option = InspectExitAt(elevation, hex, moving);
        if (option.Status != ExitStatus.Ready) return option;
        ActorLocation destination = option.Destination!;
        if (destination.Map == CurrentMap)
        {
            Current.Travel.Arrive(destination);
            return option;
        }
        return ArriveFromTransition(option);
    }
    // CE map transition to another map (exit grid or ladder): the destination area is already loaded and accepts the arrival.
    private ExitOption ArriveFromTransition(ExitOption option)
    {
        ActorLocation destination = option.Destination!;
        WorldArea target = _areas[destination.Map];
        (SavedArroyoReward Reward,SavedArroyoGlobals Globals)? reward;
        try { reward = PrepareEntryReward(destination,target); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or KeyNotFoundException)
        { return option with { Status = ExitStatus.UnavailableMap }; }
        var follower = PrepareSulikArrival(destination);
        if (follower is { Position: null }) return option with { Status = ExitStatus.BlockedDestination };
        int previousMap = CurrentMap;
        // Leaving the map ends the Sneak mode (_queue_leaving_map).
        target.Travel.Arrive(destination); CurrentMap = destination.Map; ResetSneak(); _programGlobals.Clear();
        if (follower is { Position: { } position }) PlaceSulik(previousMap, follower.Value.Key, position);
        EnterWaitingSulikMap();
        bool firstVisit = _enteredMaps.Add(destination.Map);
        RunGrazingExit(previousMap);
        RunGrazingEnter(firstVisit);
        RunKlamathEntry(firstVisit);
        RunRustledHerdArrival();
        LeaveSmileyCave(previousMap);
        RunSmileyTownArrival();
        LeaveRatCave(previousMap);
        EnterRatCave();
        EnterKlamathCanyon(); EnterKlamathFollowers();
        EnterArroyoBrahmins(); EnterKlamathBrahmins(previousMap);
        RunArgardenEnter(); RunSmokeEnter(); RunKlamathRestock();
        RunSulikMapUpdate(); // CE runs map_update_p_proc as the map is entered.
        if (reward is { } entry) { _arroyoReward = entry.Reward; _arroyoGlobals = entry.Globals; GainExperience(entry.Reward.Experience); }
        return option;
    }
    /// <summary>KLA-001: the unscripted stairs and ladders next to which the actor may stand on its current elevation.</summary>
    public IReadOnlyList<MapObject> Ladders => InCombat ? Array.Empty<MapObject>() : Current.Travel.Ladders(Location.Elevation);
    /// <summary>O(1) check for whether <paramref name="key"/> is an interactive stair/ladder on the current elevation.</summary>
    public bool IsLadder(string key) => !InCombat && Current.Travel.IsLadder(Location.Elevation, key);
    /// <summary>Stairs or a ladder (CE _obj_use): the same map changes elevation, another map loads like an exit grid.</summary>
    public ExitOption InspectLadder(string key, bool moving)
    {
        if (InCombat || HitPoints <= 0) return new(ExitStatus.Busy);
        ExitOption option = Current.Travel.InspectLadder(key, moving);
        if (option.Status != ExitStatus.ExternalMap) return option;
        try
        {
            WorldArea area = EnsureArea(option.Destination!.Map);
            return option with { Status = area.Travel.CanArrive(option.Destination) ? ExitStatus.Ready : ExitStatus.BlockedDestination };
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException or ArgumentException)
        { return option with { Status = ExitStatus.UnavailableMap }; }
    }
    public ExitOption UseLadder(string key, bool moving)
    {
        ExitOption option = InspectLadder(key, moving);
        if (option.Status != ExitStatus.Ready) return option;
        if (option.Destination!.Map == CurrentMap)
        {
            var result = Current.Travel.UseLadder(key, moving);
            if (result.Status == ExitStatus.Ready && CurrentMap == PrologueWorldMap.ToxicCaves)
                StepSmiley(Location, Array.Empty<int>());
            return result;
        }
        return ArriveFromTransition(option);
    }
    /// <summary>
    /// CE opLoadMap with an integer map: the transition carries elevation, tile and rotation -1, so the map's own entering
    /// location is used, and no town entrance is marked. Map 0 means the world map (mapSetTransition), not modeled here.
    /// The second argument only sets GVAR_LOAD_MAP_INDEX (the talk stages it); <paramref name="start"/> is a start the
    /// destination map script verifiably overrides (KlamathMerchants.GrazingStart).
    /// </summary>
    public ExitOption LoadMapFromScript(int mapId, ActorLocation? start = null)
    {
        if (start != null && start.Map != mapId) return new(ExitStatus.Invalid);
        if (InCombat || HitPoints <= 0 || OnWorldMap) return new(ExitStatus.Busy);
        if (mapId <= 0 || mapId == CurrentMap) return new(ExitStatus.Invalid);
        WorldArea area;
        try { area = EnsureArea(mapId); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException or ArgumentException)
        { return new(ExitStatus.UnavailableMap); }
        var entry = start ?? area.Travel.Entry();
        if (!area.Travel.CanArrive(entry)) return new(ExitStatus.BlockedDestination, entry);
        var option = new ExitOption(ExitStatus.Ready, entry);
        return ArriveFromTransition(option);
    }
    public void Reset()
    {
        _companionEquipment.Clear();
        _toxicElevatorState = null;
        _lyingBrahmins.Clear(); _brahminDrinks.Clear(); ResetBrahminDung();
        ResetCombatCover();
        CameronState = new SavedCameronDialogue();
        _templeProgress = null; _elderDialogue = null; _elderRepeatDialogue = null; _elderQuestDialogue = null; _elderQuestRepeatDialogue = null; _elderInventory = null; TempleToken = Guid.NewGuid(); TempleRevision = 0;
        _enteredMaps.Clear(); _enteredMaps.Add(InitialMap); _arroyoReward = null; _arroyoGlobals = null; ResetCombat(); ResetTempleDuel(); ResetSkills(); ResetMedicine(); ResetFirearms(); ResetTraps(); ResetSneak(); ResetQuests(); ResetScriptWorld(); RestoreWorldMap(null);
        foreach (WorldArea area in _areas.Values) { area.Scenery.Reset(); area.Doors.Reset(); area.Travel.Reset(); area.Items.Reset(); }
        TakeStartingInventory();
        CurrentMap = InitialMap;
        RunKlamathRestock();
        EnterKlamathCanyon(); EnterKlamathFollowers();
        _grazingLines.Clear();
        RunGrazingEnter(firstVisit: true);
    }
    // Besides the dude's own (Healing Powder, RadAway, Rad-X: their verified PROs only), a companion played by its AI packet
    // takes the other drugs of its bag (_ai_check_drugs: Stimpak, Super Stimpak, ...).
    private static bool CanRestoreConsumedItem(Prototype? prototype) =>
        HealingDrugProfile.Supported(prototype) || CompanionDrug(prototype) || RadiationDrugProfile.Supported(prototype) != null || MedicalKits.Supported(prototype) || IsAmmo(prototype) || prototype?.Pid == RubberBootsPid
        || ThrownGrenade(prototype) || ExplodingWeapon(prototype);

    internal static bool CompanionDrug(Prototype? prototype) => prototype is { Type: 0, Subtype: DrugPrototypeData.Subtype }
        && prototype.Pid is not (HealingDrugProfile.Pid or RadiationDrugProfile.RadAwayPid or RadiationDrugProfile.RadXPid);

    private static string DependenciesHash(MapDocument map) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join("\n", map.Dependencies.OrderBy(d => d.Path, StringComparer.Ordinal).Select(d => $"{d.Path}|{d.Size}|{d.Sha256}")))));
    public WorldCheckpoint Capture(string catalogHash)
    {
        ValidateScenery(Areas.Select(a => (a, a.Scenery.Capture()))); ValidateUses(); ValidateTempleExit(); ValidateElderInventory();
        return new(14, "neutral-v14", catalogHash, InitialMap, CurrentMap,
            Areas.Select(a => new SavedArea(a.Map.Prefix.Header.MapIndex, a.Map.Source.Sha256,
                DependenciesHash(a.Map), a.Travel.Location, a.Doors.Capture(), a.Items.Capture(), a.Items.CaptureUses(), a.Scenery.Capture(), a.Items.CaptureConsumed(),
                a.Items.CaptureGround() is { Length: > 0 } ground ? ground : null,
                a.Items.Stored is { Length: > 0 } stored ? stored : null)).ToArray(), _templeProgress?.Capture(),CaptureEntries(),
            CaptureCombat(), Character.Capture(), CaptureTempleDuel(), CaptureSkills(), CaptureFirearms(), SavedElder, _elderInventory, CaptureTraps(), CaptureSneak(),
            CameronState.IsDefault ? null : CameronState, CaptureWander(), CaptureDrugs(), CaptureQuests(), CaptureScriptWorld(), CaptureWorldMap(), CaptureCompanionEquipment(), _toxicElevatorState,
            CaptureLyingBrahmins());
    }
    private void RestoreElderDialogue(SavedElderState? saved)
    {
        _elderDialogue = null;
        _elderRepeatDialogue = null;
        _elderQuestDialogue = null;
        _elderQuestRepeatDialogue = null;
        if (saved == null) return;
        if (InitialMap is not (3 or 126) || !_enteredMaps.Contains(4) || _templeProgress == null
            || _arroyoReward is not { Experience: ArroyoRewardProfile.BaseExperience }
            || !_areas.TryGetValue(4, out var village) || ArroyoElderSource.Match(village.Map) == null
            || _arroyoGlobals != new ArroyoRewardProfile(village.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash).EntryGlobals())
            throw new InvalidDataException("Checkpoint elder dialogue state requires verified Arroyo entry and actor identity.");
        var questProfile = _elderQuestProfile != null ? _elderQuestProfile(village.Map) : new ArroyoElderQuestProfile(village.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash);
        if (saved.Profile == questProfile.Fingerprint)
        {
            if (saved.RepeatChoices == null)
            {
                _elderQuestDialogue = questProfile.ValidateFirst(saved.ToQuestFirstProjection());
                return;
            }
            if (saved.Choices == null) throw new InvalidDataException("Checkpoint elder repeat quest state requires first-talk choices.");
            var firstQuest = questProfile.ValidateFirst(questProfile.ProjectFirst(saved.Choices));
            var repeatQuest = questProfile.ValidateRepeat(firstQuest, saved.ToQuestProjection());
            _elderQuestDialogue = firstQuest;
            _elderQuestRepeatDialogue = repeatQuest;
            return;
        }
        var profile = _elderProfile != null ? _elderProfile(village.Map) : new ArroyoElderStateProfile();
        if (saved.RepeatChoices == null)
        {
            _elderDialogue = profile.Validate(saved.ToFirstProjection());
            return;
        }
        if (saved.Choices == null) throw new InvalidDataException("Checkpoint elder repeat state requires first-talk choices.");
        var first = profile.Validate(profile.Project(saved.Choices));
        var repeat = profile.ValidateRepeat(first, saved.ToProjection());
        _elderDialogue = first;
        _elderRepeatDialogue = repeat;
    }
    public static WorldSession Restore(Func<int, MapDocument> load, IEnumerable<int> allowedMaps, WorldCheckpoint checkpoint, string catalogHash, int initialMap = 3, Func<int, Prototype>? runtimePrototype = null,
        Func<MapDocument, TempleNpcDepartureProfile>? templeProfile = null, Func<MapDocument,ArroyoRewardProfile>? arroyoProfile = null,
        Func<MapDocument, ArroyoElderStateProfile>? elderProfile = null,
        Func<string, CharacterFile>? premade = null, IReadOnlyDictionary<int, AiPacket>? aiPackets = null,
        Func<MapDocument, ArroyoElderQuestProfile>? elderQuestProfile = null, Func<MapDocument, TempleTrapProfile>? trapProfile = null,
        Func<MapDocument, ArroyoQuestProfile>? questProfile = null, Func<ScriptDialogueProfile>? scriptProfile = null,
        Func<MapDocument, MapObject, bool>? companionEligible = null, IReadOnlyDictionary<int, PartyMemberOptions>? partyMembers = null)
    {
        if (checkpoint == null || !(checkpoint.Version == 1 && checkpoint.Profile == "neutral-v1" || checkpoint.Version == 2 && checkpoint.Profile == "neutral-v2"
            || checkpoint.Version == 3 && checkpoint.Profile == "neutral-v3" || checkpoint.Version == 4 && checkpoint.Profile == "neutral-v4"
            || checkpoint.Version == 5 && checkpoint.Profile == "neutral-v5" || checkpoint.Version == 6 && checkpoint.Profile == "neutral-v6"
            || checkpoint.Version == 7 && checkpoint.Profile == "neutral-v7" || checkpoint.Version == 8 && checkpoint.Profile == "neutral-v8"
            || checkpoint.Version == 9 && checkpoint.Profile == "neutral-v9" || checkpoint.Version == 10 && checkpoint.Profile == "neutral-v10" || checkpoint.Version == 11 && checkpoint.Profile == "neutral-v11"
            || checkpoint.Version == 12 && checkpoint.Profile == "neutral-v12" || checkpoint.Version == 13 && checkpoint.Profile == "neutral-v13"
            || checkpoint.Version == 14 && checkpoint.Profile == "neutral-v14")
            || checkpoint.Version < 14 && checkpoint.ElderInventory != null
            || checkpoint.Version < 13 && checkpoint.Skills != null || checkpoint.Version >= 13 && checkpoint.Skills == null
            || checkpoint.Version < 12 && checkpoint.Character != null || checkpoint.Version >= 12 && checkpoint.Character == null
            || checkpoint.Version < 12 && checkpoint.Duel != null || checkpoint.Version >= 12 && checkpoint.Duel == null
            || checkpoint.CatalogHash != catalogHash
            || checkpoint.Version < 10 && checkpoint.Combat != null || checkpoint.Version >= 10 && checkpoint.Combat == null
            || checkpoint.Version < 14 && (checkpoint.Combat?.Radiation != null || checkpoint.Combat?.GeckoPelts != null || checkpoint.Combat?.ToxicGoo != null
                || checkpoint.Combat?.RadiationSickness != null || checkpoint.Combat?.CritterUsed != null || checkpoint.Combat?.CritterHands != null)
            || checkpoint.Version < 10 && checkpoint.Elder != null
            || checkpoint.Version < 13 && checkpoint.Firearms != null
            || checkpoint.Version < 6 && checkpoint.Temple != null
            || checkpoint.Version < 8 && checkpoint.Entries != null
            || checkpoint.Version < 9 && checkpoint.Entries?.ArroyoGlobals != null
            || checkpoint.Version < 14 && checkpoint.Cameron != null || checkpoint.Version < 14 && checkpoint.Quests != null || checkpoint.Version < 14 && checkpoint.Script != null
            || checkpoint.Version < 14 && (checkpoint.WorldMap != null || checkpoint.Companions != null || checkpoint.ToxicElevator != null || checkpoint.Lying != null)
            || checkpoint.InitialMap != initialMap || checkpoint.Areas is not { Length: > 0 and <= 16 })
            throw new InvalidDataException("Checkpoint version, profile or catalog is incompatible.");
        var allowed = allowedMaps.ToHashSet();
        if (checkpoint.Areas.Length > allowed.Count || checkpoint.Areas.Any(a => a == null || !allowed.Contains(a.Map))
            || checkpoint.Areas.Select(a => a.Map).Distinct().Count() != checkpoint.Areas.Length
            || !checkpoint.Areas.Any(a => a.Map == initialMap) || !checkpoint.Areas.Any(a => a.Map == checkpoint.CurrentMap))
            throw new InvalidDataException("Checkpoint area set is invalid.");
        var candidate = new WorldSession(load, allowed, initialMap, runtimePrototype, templeProfile,arroyoProfile, elderProfile, premade, aiPackets, elderQuestProfile, trapProfile, questProfile, scriptProfile, partyMembers);
        // The character decides the level's HP bound checked by the combat block, so it comes first.
        try { candidate.Character = checkpoint.Character == null ? PlayerCharacter.Neutral : PlayerCharacter.Restore(checkpoint.Character, premade); }
        catch (Exception error) when (error is IOException or ArgumentException or KeyNotFoundException)
        { throw new InvalidDataException("Checkpoint premade character source is unavailable.", error); }
        // Perks change the level's HP bound too (Lifegiver); their levels are checked once XP is known.
        candidate.RestorePerks(checkpoint.Skills?.Perks);
        candidate.RestoreSwiftExperience(checkpoint.Skills?.SwiftExperience);
        candidate.RestoreMedicalExperience(checkpoint.Skills?.MedicalExperience);
        var bodyLoot = new List<(WorldArea Area, TakenItem[] Rows)>();
        foreach (SavedArea saved in checkpoint.Areas)
        {
            WorldArea area = candidate.EnsureArea(saved.Map);
            if (saved.SourceHash != area.Map.Source.Sha256 || saved.DependenciesHash != DependenciesHash(area.Map)
                || saved.Location == null || saved.Location.Map != saved.Map || saved.Session == null)
                throw new InvalidDataException("Checkpoint source or dependency fingerprints changed.");
            if (checkpoint.Version == 1 && saved.Taken != null || checkpoint.Version >= 2 && saved.Taken == null
                || checkpoint.Version < 3 && saved.Uses != null || checkpoint.Version >= 3 && saved.Uses == null
                || checkpoint.Version < 4 && saved.Replacements != null || checkpoint.Version >= 4 && saved.Replacements == null
                || checkpoint.Version < 11 && saved.Consumed != null || checkpoint.Version >= 11 && saved.Consumed == null
                || saved.Ground is { Length: 0 } || checkpoint.Version < 13 && saved.Ground != null
                || saved.Stored is { Length: 0 } || checkpoint.Version < 14 && saved.Stored != null)
                throw new InvalidDataException("Checkpoint item state does not match its schema version.");
            // Items taken from bodies wait for the corpses, which the combat block restores below.
            TakenItem[] taken = saved.Taken ?? Array.Empty<TakenItem>();
            // Script-created bodies and pelts on native geckos are installed after their scripts and combat outcomes.
            bool Body(TakenItem t) => t?.OwnerKey != null && (area.Items.IsBody(t.OwnerKey)
                || t.OwnerKey.StartsWith(SpawnedKeyPrefix(saved.Map), StringComparison.Ordinal)
                || candidate.KlamathGeckoSource(saved.Map, t.OwnerKey) != null || candidate.ScorpionTailSource(saved.Map, t.OwnerKey) != null);
            bodyLoot.Add((area, taken.Where(Body).ToArray()));
            var nativeTaken = taken.Where(t => !Body(t)).ToArray();
            var nativeKeys = nativeTaken.Where(t => t?.ItemKey != null).Select(t => t.ItemKey).ToHashSet(StringComparer.Ordinal);
            area.Items.Restore(nativeTaken, saved.Uses ?? Array.Empty<ItemUseAllocation>(),
                (saved.Consumed ?? Array.Empty<ConsumedItem>()).Where(c => c?.ItemKey != null && nativeKeys.Contains(c.ItemKey)).ToArray(),
                CanRestoreConsumedItem);
            bool killed = checkpoint.Duel?.Outcome == TempleDuelOutcome.Killed;
            area.Doors.Restore(candidate.NormalizeToxicElevatorDoor(saved, checkpoint.ToxicElevator),
                checkpoint.Version >= 5, checkpoint.Version >= 7 && (checkpoint.Temple != null || killed), killed);
        }
        // A save made before the starting kit existed still began with artemple's Initial_Inven spear: it is carried.
        candidate.TakeStartingInventory();
        var scenes = checkpoint.Areas.Select(a => (Area: candidate._areas[a.Map], Records: a.Replacements ?? Array.Empty<SceneryReplacement>())).ToArray();
        candidate.ValidateScenery(scenes);
        foreach (var scene in scenes) scene.Area.Scenery.ApplyPrepared(ScenerySession.Prepare(scene.Records));
        candidate.RestoreTempleProgress(checkpoint.Temple);
        candidate.RestoreEntries(checkpoint);
        candidate.RestoreToxicElevator(checkpoint.ToxicElevator);
        candidate.RestoreQuests(checkpoint.Quests);
        candidate.RestoreScriptState(checkpoint.Script);
        candidate.RestoreRatCollapse(checkpoint.Script?.RatCollapse, checkpoint.CurrentMap,
            checkpoint.Combat?.GameTime ?? Combat.CriticalRules.GameStartTicks);
        candidate.RestoreElderDialogue(checkpoint.Elder);
        candidate.SetCameronDialogue(checkpoint.Cameron);
        candidate.RestoreElderInventory(checkpoint);
        candidate.RestoreCompanionRoster(checkpoint.Companions, companionEligible);
        candidate.RestoreCombat(checkpoint.Combat, checkpoint.Duel?.Outcome == TempleDuelOutcome.Killed);
        // After the created critters (the pen's herd) and the dead: a lying brahmin is a living one.
        candidate.RestoreLyingBrahmins(checkpoint.Lying);
        candidate.RestoreBrahminDung(checkpoint.Script?.Dung, checkpoint.CurrentMap);
        candidate.ValidateKeengDeath();
        candidate.ValidateCompanionCombatPositions();
        candidate.RestoreMerchantCombat(checkpoint.Script);
        candidate.RestoreKlamathGeckoPelts(checkpoint.Combat?.GeckoPelts);
        candidate.RestoreCritterUsed(checkpoint.Combat?.CritterUsed);
        candidate.RestoreCritterHands(checkpoint.Combat?.CritterHands);
        candidate.RestoreScorpionTails();
        foreach (var (area, rows) in bodyLoot) area.Items.RestoreBodyLoot(rows);
        // Script grants and takes act on carried items, which body loot completes; dropped or stored grants follow.
        candidate.RestoreScriptItems(checkpoint.Script);
        candidate.ValidateRatCollapseCause();
        foreach (SavedArea saved in checkpoint.Areas.Where(a => a.Consumed != null))
        {
            var items = candidate._areas[saved.Map].Items;
            var native = items.CaptureConsumed().Select(c => c.ItemKey).ToHashSet(StringComparer.Ordinal);
            items.RestoreScriptConsumed(saved.Consumed!.Where(c => c?.ItemKey == null || !native.Contains(c.ItemKey)), CanRestoreConsumedItem);
        }
        candidate.ValidateGooBoots();
        // Thrown units may come from body loot, so they follow it; the challenge chest's custody comes next.
        foreach (SavedArea saved in checkpoint.Areas)
            if (saved.Ground != null) candidate._areas[saved.Map].Items.RestoreGround(saved.Ground, allowed.Contains);
        candidate.RestoreTempleDuel(checkpoint.Duel);
        candidate.RestoreStorage(checkpoint);
        candidate.RestoreFirearms(checkpoint.Firearms);
        candidate.RestoreCompanionEquipment(checkpoint.Companions);
        candidate.RestoreTraps(checkpoint.Traps);
        candidate.RestoreSneak(checkpoint.Sneak);
        candidate.RestoreHands(checkpoint.Combat?.Hands);
        candidate.ValidatePerks();
        candidate.RestoreSkills(checkpoint.Skills);
        candidate.RestoreMedicalUses(checkpoint.Skills?.FirstAidUses, checkpoint.Skills?.DoctorUses);
        candidate.ValidateTempleExit();
        candidate.ValidatePlantDeaths(); candidate.ValidateGeckoCounts();
        candidate.ValidateUses();
        candidate.ValidateElderInventory();
        foreach (SavedArea saved in checkpoint.Areas) candidate._areas[saved.Map].Travel.Arrive(saved.Location);
        candidate.CurrentMap = checkpoint.CurrentMap;
        candidate._grazingLines.Clear();
        candidate.RestoreGrazing(checkpoint.Script?.TorrTimer);
        candidate.RestoreSmiley(checkpoint.Script?.SmileyPosition, checkpoint.WorldMap?.Active == true);
        // map_enter_p_proc runs on a load too: Yellow's team 51, Torr's set_critter.
        candidate.EnterKlamathFollowers();
        candidate.EnterWaitingSulikMap();
        candidate.RestoreWander(checkpoint.Wander);
        candidate.RestoreDrugs(checkpoint.Drugs);
        candidate.RestoreWorldMap(checkpoint.WorldMap);
        // KLA-001 slice 38: a load runs start again: Vic's door locks, its trap follows the restored locals.
        candidate.LoadVicDoor();
        return candidate;
    }
    private void ValidateUses()
    {
        var ids = new HashSet<Guid>();
        var navigations = new Dictionary<(int Map, int Elevation), HexNavigation>();
        foreach (WorldItemUse use in ItemUses)
        {
            ActorLocation position = use.Allocation.Placement;
            if (!ids.Add(use.Allocation.Id) || !_areas.TryGetValue(position.Map, out WorldArea? placementArea)
                || !placementArea.Map.Prefix.Layers.Any(l => l.Elevation == position.Elevation))
                throw new InvalidDataException("Item-use identity or placement area is invalid.");
            var level = (position.Map, position.Elevation);
            if (!navigations.TryGetValue(level, out HexNavigation? navigation))
                navigations[level] = navigation = placementArea.Doors.Navigation(position.Elevation);
            if (navigation.IsExit(position.Hex) || navigation.BlockersAt(position.Hex).Any(b => !IsRatRubble(b.Key) && (!b.IsDoor
                || placementArea.Doors.Get(b.Key) is not DoorState door || door.Scripted && placementArea.Doors.TempleDoor?.SourceKey != b.Key
                    && placementArea.Doors.InitialTempleGateKey != b.Key)))
                throw new InvalidDataException("Item-use placement is not valid on the restored geometry.");
        }
    }
}
