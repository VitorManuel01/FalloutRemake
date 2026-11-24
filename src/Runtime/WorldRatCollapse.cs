using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record SavedRatCollapse([property: JsonRequired] Guid Cause, [property: JsonRequired] int First,
    [property: JsonRequired] int LiveSteps, long? Due, bool Forced, bool Won, bool GrateRemoved, bool KeengRemoved);

internal static class RatCollapseProfile
{
    internal const int Map = PrologueWorldMap.RatCaves, Elevation = 2, Delay = 30, Award = 600, MessageList = 1486;
    internal const int SupportPid = 0x020003CF, GratePid = 0x020003CC, GrateHex = 20306, BlockerPid = 0x02000043;
    internal sealed record Beam(int Sid, int Hex, string Hash, int[] Order, (int Left, int Right, int Top, int Bottom) Bounds,
        (int Pid, int[] Tiles)[] Rubble);

    // The RPU damage, timed-event and force-destroy branches use the same debris coordinates for each support.
    internal static readonly Beam[] Beams =
    {
        new(0x03000005, 22300, "BA7A6E0730F18D2C314AC0D7610700A262D3E26DCB74DC76A7D930529B7C89D6", new[] { 0, 2, 3, 1 },
            (96, 103, 108, 117), new (int, int[])[]
            {
                (BlockerPid, new[] { 21298, 21499, 21500, 21701, 21702, 21903, 22894, 23094, 23294, 23107, 23307, 23703, 23702, 23701 }),
                (0x02000197, new[] { 22700, 22300, 22904, 22702 })
            }),
        new(0x03000004, 26332, "22FE504BB033C7AB860BCDEB7B65B151EDFA72612E6EA0B0A630DB5FEF66B737", new[] { 1, 3, 0, 2 },
            (128, 136, 121, 132), new (int, int[])[]
            {
                (BlockerPid, new[] { 24725, 24925, 24533, 24332, 24331, 24130, 24129, 26935, 26934, 27133, 26932, 27131, 27130, 27129 }),
                (0x02000050, new[] { 26931 }), (0x02000051, new[] { 25729, 26733 }),
                (0x02000197, new[] { 26532, 25131, 25733 })
            }),
        new(0x03000003, 26304, "DED5C2C1A4C0918E731ECA9A1326DDD07CF6D0DC34929168A6F4FC9E28CE6F3A", new[] { 2, 0, 3, 1 },
            (100, 112, 125, 139), new (int, int[])[]
            {
                (BlockerPid, new[] { 24901, 24902, 25103, 25497, 25697, 27113, 27313, 27513, 27713 }),
                (0x02000051, new[] { 23104 }), (0x02000197, new[] { 26704, 26507, 27108 })
            }),
        new(0x03000002, 18300, "C1CAD05B6DDDDAD042AA1338DFF7EC2AFDD2EFC871DDB816C7EA3155252960BE", new[] { 3, 0, 2, 1 },
            (96, 104, 85, 96), new (int, int[])[]
            {
                (BlockerPid, new[] { 17505, 17705, 17694, 17494, 17294, 19103, 18902, 19101, 19100, 19299, 19098, 19102, 19302, 19502, 19702 }),
                (0x0200004E, new[] { 19904, 19503, 19704, 20104 }),
                (0x02000051, new[] { 18702, 18302, 17703, 20103, 19502 }),
                (0x02000197, new[] { 17700, 17702, 18501 })
            })
    };

    internal static bool Verified(MapDocument map) => map.Prefix.Header.MapIndex == Map && KlamathRats.VerifiedMap(map)
        && Beams.Select((beam, i) => map.AllObjects.Any(o => o.Header is { Pid: SupportPid, Elevation: Elevation }
            && o.Header.Sid == beam.Sid && o.Header.Tile == beam.Hex)
            && map.ScriptBindings.Any(b => b.Sid == beam.Sid && b.Program.Path == $"scripts/ktcavn{i + 1}.int"
                && b.Program.Sha256 == beam.Hash)).All(match => match);

    internal static int Trigger(ActorLocation center, int radius) => center is { Map: Map, Elevation: Elevation }
        ? Array.FindIndex(Beams, beam => FalloutGrid.Distance(center.Hex, beam.Hex) <= radius) : -1;

    internal static bool AwardAvailable(IEnumerable<int> collapsed) => new[] { 0, 2, 3 }.All(collapsed.Contains);
}

public sealed partial class WorldSession
{
    private SavedRatCollapse? _ratCollapse;
    private MapObject[] _ratRubble = Array.Empty<MapObject>();
    private readonly List<string> _ratCollapseLines = new();

    public int RatCollapseStage => _ratCollapse is { Forced: true } ? 4 : _ratCollapse?.LiveSteps ?? 0;
    public MapObject[] RatCaveRubble(int map) => map == RatCollapseProfile.Map ? _ratRubble.ToArray() : Array.Empty<MapObject>();
    private bool IsRatRubble(string key) => _ratRubble.Any(o => o.Key == key);
    public string[] TakeRatCollapseLines()
    {
        var lines = _ratCollapseLines.ToArray();
        _ratCollapseLines.Clear();
        return lines;
    }

    private MapObject ProjectRatCollapse(int map, MapObject source)
    {
        if (map != RatCollapseProfile.Map || _ratCollapse is not { } state) return source;
        int removed = state.Forced || state.LiveSteps == 4 ? 4 : state.LiveSteps - 1;
        bool hide = source.Header.Pid switch
        {
            RatCollapseProfile.SupportPid => RatCollapseProfile.Beams[state.First].Order.Take(removed)
                .Any(beam => RatCollapseProfile.Beams[beam].Sid == source.Header.Sid),
            RatCollapseProfile.GratePid => state.GrateRemoved && source.Header is { Elevation: 2, Tile: RatCollapseProfile.GrateHex },
            KlamathRats.KeengPid => state.KeengRemoved && source.Header.Sid == KlamathRats.KeengSid
                && !IsDefeated(map, source.Key),
            _ => false,
        };
        return hide ? source with { Header = source.Header with { Flags = source.Header.Flags | HexNavigation.Hidden } } : source;
    }

    private MapObject[]? BuildRatRubble(SavedRatCollapse state)
    {
        var ids = new Dictionary<int, (Prototype Prototype, int Flags)>();
        foreach (var (pid, fid) in new[] { (0x02000043, 0x02000015), (0x02000197, 0x02000199), (0x02000051, 0x020000B0),
                     (0x0200004E, 0x020000AD), (0x02000050, 0x020000AF) })
        {
            if (ItemPrototype(RatCollapseProfile.Map, pid) is not { Type: 2 } prototype || prototype.Fid != fid) return null;
            ids.Add(pid, (prototype, BinaryPrimitives.ReadInt32BigEndian(prototype.RawBytes.AsSpan(20, 4))));
        }
        var rubble = new List<MapObject>();
        foreach (int beam in RatCollapseProfile.Beams[state.First].Order.Take(state.Forced ? 4 : state.LiveSteps))
        foreach (var (pid, tiles) in RatCollapseProfile.Beams[beam].Rubble)
        foreach (int tile in tiles)
        {
            var (prototype, flags) = ids[pid];
            var header = new ObjectHeader(int.MaxValue - rubble.Count, tile, 0, 0, 0, 0, 0, 0, prototype.Fid,
                flags & ~HexNavigation.Hidden, RatCollapseProfile.Elevation, pid, -1, 0, 0, 0, -1, -1);
            rubble.Add(new($"rat-cave-rubble:{beam}:{pid}:{tile}", -1, 0, 0, header.Elevation, header, 0, 0, 0,
                prototype.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>()));
        }
        return rubble.ToArray();
    }

    private void StartRatCollapse(WorldItemUse use, ExplosiveProfile profile)
    {
        if (CurrentMap != RatCollapseProfile.Map || _ratCollapse != null || ScriptProfile() is not { KeengDeathProgram: not null }
            || !RatCollapseProfile.Verified(Current.Map)) return;
        int first = RatCollapseProfile.Trigger(use.Allocation.Placement, profile.SceneryRadius);
        if (first < 0) return;
        var state = new SavedRatCollapse(use.Allocation.Id, first, 1, RatCollapseClock + RatCollapseProfile.Delay, false, false, false, false);
        var rubble = BuildRatRubble(state);
        if (rubble == null) return;
        _ratCollapse = state;
        _ratRubble = rubble;
        ApplyRatBeam(first, initial: true);
    }

    private long RatCollapseClock => _activeFight?.GameTime ?? GameTime;

    private void MarkRatBeamCollapsed(int beam)
    {
        _scriptMapVars[(RatCollapseProfile.Map, beam)] = 1;
        int sid = RatCollapseProfile.Beams[beam].Sid;
        if (LocalBlock(RatCollapseProfile.Map, sid)?.ToArray() is { Length: > 0 } locals)
        {
            locals[0] = 1;
            _scriptLocals[(RatCollapseProfile.Map, sid)] = locals;
        }
    }

    private void ApplyRatBeam(int beam, bool initial)
    {
        MarkRatBeamCollapsed(beam);
        var profile = ScriptProfile()!;
        _ratCollapseLines.Add(profile.Message(RatCollapseProfile.MessageList, initial ? 101 : 105));
        if (initial) _ratCollapseLines.Add(profile.Message(RatCollapseProfile.MessageList, 104));

        int elevation = _activeFight?.Combatants.FirstOrDefault(c => c.IsPlayer)?.Elevation ?? Location.Elevation;
        if (beam == 3 && elevation == RatCollapseProfile.Elevation) _ratCollapse = _ratCollapse! with { GrateRemoved = true };
        if (GlobalValue(KlamathRats.Quest) != KlamathRats.Resolved
            && RatCollapseProfile.AwardAvailable(RatCollapseProfile.Beams[_ratCollapse!.First].Order.Take(_ratCollapse.LiveSteps)))
        {
            _ratCollapse = _ratCollapse with { Won = true };
            _scriptGlobals[KlamathRats.Quest] = KlamathRats.Resolved;
            _scriptGlobals[48] = GlobalValue(48) + 5;
            int karma = _scriptGlobals[0] = GlobalValue(0) + 50;
            long effective = (long)karma * (Perks.Has(Perk.KarmaBeacon) ? 2 : 1);
            int tier = effective switch
            {
                >= 1000 => 37, >= 750 => 38, >= 500 => 39, >= 250 => 40, > -250 => 41,
                > -500 => 42, > -750 => 43, > -1000 => 44, _ => 45,
            };
            for (int flag = 37; flag <= 45; flag++) _scriptGlobals[flag] = flag == tier ? 1 : 0;
            _scriptExperience += RatCollapseProfile.Award;
            GainExperience(RatCollapseProfile.Award);
            _ratCollapseLines.Add(profile.Message(RatCollapseProfile.MessageList, 103));
        }
        TempleRevision++;
        if (CurrentMap != RatCollapseProfile.Map) return;
        int hex = _activeFight?.Combatants.FirstOrDefault(c => c.IsPlayer)?.Hex ?? Location.Hex;
        var (left, right, top, bottom) = RatCollapseProfile.Beams[beam].Bounds;
        if (hex % 200 < left || hex % 200 > right || hex / 200 < top || hex / 200 > bottom) return;
        if (_activeFight is { } combat) combat.ApplyCaveInDeath();
        else _playerDamage = MaxHitPoints;
    }

    private void AdvanceRatCollapse(long clock)
    {
        while (_ratCollapse is { Due: long due, LiveSteps: < 4 } state && due <= clock && HitPoints > 0
            && _activeFight?.Combatants.FirstOrDefault(c => c.IsPlayer)?.Alive != false)
        {
            int beam = RatCollapseProfile.Beams[state.First].Order[state.LiveSteps];
            int steps = state.LiveSteps + 1;
            _ratCollapse = state with { LiveSteps = steps, Due = steps == 4 ? null : due + RatCollapseProfile.Delay };
            _ratRubble = BuildRatRubble(_ratCollapse) ?? throw new InvalidDataException("Rat Caves rubble prototypes disappeared.");
            ApplyRatBeam(beam, initial: false);
        }
    }

    internal void AdvanceRatCollapseInCombat(Combat.CombatSession session)
    {
        if (ReferenceEquals(session, _activeFight)) AdvanceRatCollapse(session.GameTime);
    }

    private void LeaveRatCave(int previousMap)
    {
        if (previousMap == RatCollapseProfile.Map && CurrentMap != previousMap && _ratCollapse is { Due: not null } state)
            _ratCollapse = state with { Due = null };
    }

    private void EnterRatCave()
    {
        if (CurrentMap != RatCollapseProfile.Map || _ratCollapse is not { } state) return;
        if (!state.Forced && state.LiveSteps < 4 && state.Due == null)
        {
            state = state with { Forced = true, GrateRemoved = state.GrateRemoved || Location.Elevation == RatCollapseProfile.Elevation };
            for (int beam = 0; beam < RatCollapseProfile.Beams.Length; beam++) MarkRatBeamCollapsed(beam);
            _ratRubble = BuildRatRubble(state) ?? throw new InvalidDataException("Rat Caves rubble prototypes disappeared.");
        }
        if (state.Won)
        {
            state = state with { KeengRemoved = true };
            foreach (MapObject keeng in Current.Map.AllObjects.Where(o => o.Header is { Pid: KlamathRats.KeengPid, Sid: KlamathRats.KeengSid }
                         && !IsDefeated(CurrentMap, o.Key)))
                _survivors.Remove((CurrentMap, keeng.Key));
        }
        _ratCollapse = state;
    }

    private void RestoreRatCollapse(SavedRatCollapse? saved, int currentMap, long clock)
    {
        if (saved == null)
        {
            if (_scriptMapVars.Any(v => v.Key.Map == RatCollapseProfile.Map && v.Key.Index is >= 0 and <= 3 && v.Value != 0))
                throw new InvalidDataException("Checkpoint support variables have no Rat Caves collapse.");
            return;
        }
        if (saved.First is < 0 or > 3 || saved.LiveSteps is < 1 or > 4
            || !_enteredMaps.Contains(RatCollapseProfile.Map) || !_areas.TryGetValue(RatCollapseProfile.Map, out var area)
            || ScriptProfile() is not { KeengDeathProgram: not null } || !RatCollapseProfile.Verified(area.Map)
            || saved.Forced && (saved.LiveSteps == 4 || saved.Due != null)
            || saved.Due is long due && (currentMap != RatCollapseProfile.Map || saved.LiveSteps == 4 || due <= clock || due - clock > RatCollapseProfile.Delay)
            || saved.Due == null && !saved.Forced && saved.LiveSteps < 4 && currentMap == RatCollapseProfile.Map
            || saved.KeengRemoved && !saved.Won)
            throw new InvalidDataException("Checkpoint Rat Caves collapse state is invalid.");
        var live = RatCollapseProfile.Beams[saved.First].Order.Take(saved.LiveSteps).ToHashSet();
        if (saved.Won && (!RatCollapseProfile.AwardAvailable(live) || GlobalValue(KlamathRats.Quest) != KlamathRats.Resolved || ScriptExperience < RatCollapseProfile.Award)
            || saved.GrateRemoved && !saved.Forced && !live.Contains(3)
            || Enumerable.Range(0, 4).Any(beam => ScriptVariable(IntVariableScope.Map, beam, RatCollapseProfile.Map)
                != (saved.Forced || live.Contains(beam) ? 1 : 0)))
            throw new InvalidDataException("Checkpoint Rat Caves collapse variables disagree with its events.");
        _ratCollapse = saved;
        _ratRubble = BuildRatRubble(saved) ?? throw new InvalidDataException("Checkpoint Rat Caves rubble prototypes changed.");
    }

    private void ValidateRatCollapseCause()
    {
        if (_ratCollapse is not { } state) return;
        var cause = ItemUses.SingleOrDefault(u => u.Allocation.Id == state.Cause);
        if (cause?.Allocation.Phase != ItemUsePhase.Consumed || ProfileForExplosive(cause) is not { } profile
            || RatCollapseProfile.Trigger(cause.Allocation.Placement, profile.SceneryRadius) != state.First)
            throw new InvalidDataException("Checkpoint Rat Caves collapse has no matching consumed explosive.");
    }
}
