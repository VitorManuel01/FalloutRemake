using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>Read-only binding of compound sources to the original map and current navigation.</summary>
public sealed class WorldCompoundCoverBinding
{
    private sealed record SourceStamp(string Key, ObjectHeader OriginalHeader, ObjectHeader ProjectedHeader, HexBlocker? Shot, HexBlocker? Walk);
    private readonly WorldSession _owner;
    private readonly WorldArea _area;
    private readonly Guid _sessionToken, _resetToken;
    private readonly int _map, _elevation;
    private readonly string _hash;
    private readonly CompoundCoverProfile _registered, _active;
    private readonly SourceStamp[] _stamps;
    public int CapturedSourceCount => _active.Sources.Count;
    public int CapturedVolumeCount => _active.VolumeCount;
    public IReadOnlyList<string> InactiveSourceKeys { get; }

    private WorldCompoundCoverBinding(WorldSession world, int map, string hash, int elevation, CompoundCoverProfile profile)
    {
        _owner = world; _area = world.Current; _sessionToken = world.SessionToken; _resetToken = world.TempleToken;
        _map = map; _hash = hash; _elevation = elevation; _registered = profile;
        if (!ContextMatches(world)) throw new InvalidDataException("Compound cover map/hash/elevation differs from the active world.");
        var capture = CaptureCurrent(); _active = capture.Profile; _stamps = capture.Stamps;
        if (!ContextMatches(world)) throw new InvalidDataException("Compound binding context changed during capture.");
        var active = new HashSet<string>(_active.Sources.Select(s => s.SourceKey), StringComparer.Ordinal);
        InactiveSourceKeys = Array.AsReadOnly(_registered.Sources.Where(s => !active.Contains(s.SourceKey)).Select(s => s.SourceKey).ToArray());
    }

    public static WorldCompoundCoverBinding Create(WorldSession world, int map, string sourceHash, int elevation, CompoundCoverProfile profile)
    {
        ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(profile);
        if (map < 0 || string.IsNullOrWhiteSpace(sourceHash) || elevation is < 0 or > 2)
            throw new ArgumentException("Invalid compound binding context.");
        return new(world, map, sourceHash, elevation, profile);
    }

    private bool ContextMatches(WorldSession world) => ReferenceEquals(world, _owner) && world.SessionToken == _sessionToken
        && world.TempleToken == _resetToken && world.CurrentMap == _map && world.Location.Elevation == _elevation
        && ReferenceEquals(world.Current, _area) && world.Current.Map.Prefix.Header.MapIndex == _map
        && string.Equals(world.Current.Map.Source.Sha256, _hash, StringComparison.Ordinal);

    public bool IsCurrent(WorldSession world) => CurrentNavigation(world) != null;

    private HexNavigation? CurrentNavigation(WorldSession world)
    {
        if (!ContextMatches(world)) return null;
        try
        {
            var capture = CaptureCurrent();
            return ContextMatches(world) && _stamps.SequenceEqual(capture.Stamps) ? capture.Navigation : null;
        }
        catch (InvalidDataException) { return null; }
    }

    internal (CompoundCoverProfile Profile, HexNavigation Navigation)? TryCaptureForCombat(WorldSession world)
    {
        if (_registered.Sources.Any(source => source.Height != CoverHeight.Tall)) return null;
        return CurrentNavigation(world) is { } navigation ? (_active, navigation) : null;
    }

    internal (CompoundCoverProfile Profile, HexNavigation Navigation) CaptureForExperimentalCombat(WorldSession world) =>
        TryCaptureForCombat(world) ?? throw new InvalidDataException("Compound cover binding is stale or contains a non-tall source.");

    public bool TryEvaluate(WorldSession world, int attackerHex, int targetHex, out CoverResult result)
    {
        result = CoverResult.None;
        if (!IsCurrent(world)) return false;
        result = _active.Evaluate(attackerHex, targetHex, _elevation);
        return true;
    }

    private (CompoundCoverProfile Profile, SourceStamp[] Stamps, HexNavigation Navigation) CaptureCurrent()
    {
        // Navigation is obtained here from the owning session, never supplied by a caller holding an old snapshot.
        var nav = _owner.Current.Doors.Navigation(_elevation);
        if (nav.Elevation != _elevation || nav.DoorFlagDisagreements != 0)
            throw new InvalidDataException("Compound binding navigation has inconsistent door/elevation state.");
        var originals = new Dictionary<string, MapObject>(StringComparer.Ordinal);
        foreach (var obj in _owner.Current.Map.ObjectLayers.SelectMany(layer => layer.Objects))
            if (!originals.TryAdd(obj.Key, obj)) throw new InvalidDataException("Duplicate original root identity.");
        var active = new List<CompoundCoverSource>(); var stamps = new List<SourceStamp>();
        foreach (var shape in _registered.Sources)
        {
            if (shape.Elevation != _elevation || !originals.TryGetValue(shape.SourceKey, out var original)
                || original.Header.Tile != shape.Hex || original.Header.Elevation != _elevation)
                throw new InvalidDataException("Compound source is unknown, an inventory record, displaced or on another elevation.");
            var h = original.Header;
            var projected = _owner.Current.Doors.ProjectObject?.Invoke(original) ?? original;
            if (projected.Key != shape.SourceKey) throw new InvalidDataException("Projected source identity differs from its map root.");
            int type = (h.Fid >> 24) & 15;
            bool door = (h.Pid >> 24) == 2 && original.Subtype == 0, multi = (h.Flags & HexNavigation.Multihex) != 0;
            if (type is not (2 or 3) || shape.Height == CoverHeight.Low && (type != 2 || door || multi))
                throw new InvalidDataException("Compound source kind is incompatible with the established cover rules.");
            var expected = new HexBlocker(shape.SourceKey, h.Id, h.Tile, type, door, multi);
            HexBlocker? Match(IReadOnlyList<HexBlocker> rows)
            {
                var found = rows.Where(row => row.Key == shape.SourceKey).ToArray();
                if (found.Length > 1 || found.Any(row => row != expected))
                    throw new InvalidDataException("Navigation blocker identity differs from its original map root.");
                return found.SingleOrDefault();
            }
            var shot = Match(nav.ShotBlockersAt(shape.Hex)); var walk = Match(nav.BlockersAt(shape.Hex));
            stamps.Add(new(shape.SourceKey, h, projected.Header, shot, walk));
            if (shot != null && (!door || walk != null))
            {
                // No measured effective-pose stamp exists in this isolated contract yet. Reject active pose/model changes.
                if ((projected.Header with { Flags = h.Flags }) != h || projected.Subtype != original.Subtype)
                    throw new InvalidDataException("Active source pose/model differs from the original measured anchor.");
                active.Add(shape);
            }
        }
        return (new CompoundCoverProfile(active), stamps.ToArray(), nav);
    }
}
