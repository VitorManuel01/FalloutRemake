using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// The Duntons' alarm switch in Downtown (MVAR 17, read by <c>kcdunton.int</c>'s critter_p_proc, <see cref="KlamathDuntons"/>).
/// Same logic in the RPU (recompiled) and Vanilla programs, pinned by size and hash:
/// <list type="bullet">
/// <item><c>trespass.int</c>, a spatial: <c>spatial_p_proc: if (source_obj == dude_obj) { set_map_var(17, 1);
/// add_timer_event(self_obj, game_ticks(3), 0); }</c> and <c>timed_event_p_proc: set_map_var(17, 0)</c>.</item>
/// <item><c>stuff.int</c>, on objects: use_p_proc, use_skill_on_p_proc, use_obj_on_p_proc and pickup_p_proc call
/// <c>signal_critter</c> (the same set and timer), with no check of the source and no override.</item>
/// </list>
/// </summary>
internal static class KlamathTrespass
{
    internal const string Program = "scripts/trespass.int", StuffProgram = "scripts/stuff.int";
    /// <summary>game_ticks(3): the switch stays on 3 seconds after each signal.</summary>
    internal const int SignalTicks = 30;
    internal static readonly (int Size, string Sha256)[] Programs =
    {
        (380, "F8FE08748B8751C3CDB2AC31D1F1F50AD039F8F0FBD5F12488054DF17433D6B8"),
        (2360, "BDBBB30C954B27FE4E46E1A058DEFE1E1AD5527A6BB1FB368CDF411417660778"),
    };
    internal static readonly (int Size, string Sha256)[] StuffPrograms =
    {
        (734, "925AF35B1A3D755585BEDE6088AF40183EA646B7B2DE2330CD5D4B9EFC97CB81"),
        (2538, "0790DA9ACAE6AF1D515DCE969E53854EB14974B08B6476D842209EB041A54DD3"),
    };

    internal static bool Pinned(ScriptBinding binding, string path, (int Size, string Sha256)[] versions)
        => binding.Program.Path == path && versions.Any(v => v.Size == binding.Program.Size && v.Sha256 == binding.Program.Sha256);
}

public sealed partial class WorldSession
{
    // The pending timed_event_p_proc of trespass/stuff (ticks left); each one, when it fires, sets MVAR 17 back to 0.
    // Not saved (a load starts with none; CE saves its event queue, so a load within the 3 seconds differs: inference).
    private readonly List<int> _trespassTimers = new();
    private int _trespassMap = -1;

    /// <summary>The <c>trespass</c> spatials of Downtown (hex, elevation, radius); empty elsewhere.</summary>
    public IReadOnlyList<KlamathTriggerSpatial> TrespassSpatials => CurrentMap != KlamathDuntons.Map ? Array.Empty<KlamathTriggerSpatial>()
        : ReadSpatials(CurrentMap, Current.Map, b => KlamathTrespass.Pinned(b, KlamathTrespass.Program, KlamathTrespass.Programs));

    /// <summary>The Downtown objects that carry <c>stuff.int</c> (their use or pickup signals the Duntons).</summary>
    public IReadOnlyList<MapObject> TrespassStuff
    {
        get
        {
            if (CurrentMap != KlamathDuntons.Map) return Array.Empty<MapObject>();
            var sids = Current.Map.ScriptBindings.Where(b => KlamathTrespass.Pinned(b, KlamathTrespass.StuffProgram, KlamathTrespass.StuffPrograms))
                .Select(b => b.Sid).ToHashSet();
            return Current.Map.AllObjects.Where(o => sids.Contains(o.Header.Sid)).ToArray();
        }
    }

    /// <summary>The stuff.int containers of Downtown open (their use_p_proc only signals, <see cref="UseContainer"/>).</summary>
    private void BindTrespassStuff(MapDocument map, ItemTransferSession items)
    {
        var sids = map.ScriptBindings.Where(b => KlamathTrespass.Pinned(b, KlamathTrespass.StuffProgram, KlamathTrespass.StuffPrograms))
            .Select(b => b.Sid).ToHashSet();
        var shelves = map.AllObjects.Where(o => sids.Contains(o.Header.Sid) && o.Header.Pid >> 24 == 0 && o.Subtype == 1)
            .Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        if (shelves.Count != 0) items.ScriptedContainerOpens = shelves.Contains;
    }

    /// <summary>
    /// The dude uses (opens) a container: CE runs its use_p_proc before the loot screen. For Downtown's stuff.int shelves that
    /// is signal_critter (MVAR 17 on for 3 seconds), which never overrides. Ready when the dude can open it from where he stands.
    /// </summary>
    public ItemTakeStatus UseContainer(string owner, bool moving)
    {
        if (_activeFight != null) return ItemTakeStatus.Busy;
        ItemTakeStatus access = Current.Items.AccessContainer(owner, Location, Current.Doors.Navigation(Location.Elevation), moving);
        if (access == ItemTakeStatus.Ready && TrespassStuff.Any(o => o.Key == owner)) SignalTrespass();
        return access;
    }

    private static KlamathTriggerSpatial[] ReadSpatials(int mapId, MapDocument map, Func<ScriptBinding, bool> program)
    {
        var sids = map.ScriptBindings.Where(program).Select(b => b.Sid).ToHashSet();
        return map.ActiveScripts.Where(s => sids.Contains(s.Sid) && s.Sid >> 24 == 1 && s.TypeWords.Length == 2 && (s.Flags & 2) == 0)
            .Select(s => new KlamathTriggerSpatial(mapId, s.Sid, s.TypeWords[0] & 0x3FFFFFF, (s.TypeWords[0] >> 29) & 7, s.TypeWords[1]))
            .ToArray();
    }

    /// <summary>signal_critter / trespass spatial_p_proc: MVAR 17 = 1 and one more 3-second timer that sets it back to 0.</summary>
    private void SignalTrespass()
    {
        if (_trespassMap != CurrentMap) { _trespassTimers.Clear(); _trespassMap = CurrentMap; }
        _scriptMapVars[(CurrentMap, KlamathDuntons.AlarmVariable)] = 1;
        _trespassTimers.Add(KlamathTrespass.SignalTicks);
        TempleRevision++;
    }

    /// <summary>The dude's step onto <see cref="Location"/>: every trespass spatial whose radius holds it signals.</summary>
    private bool EnterTrespassHex()
    {
        bool signalled = false;
        foreach (KlamathTriggerSpatial spatial in TrespassSpatials)
        {
            if (spatial.Elevation != Location.Elevation || FalloutGrid.Distance(spatial.Tile, Location.Hex) > spatial.Radius) continue;
            SignalTrespass();
            signalled = true;
        }
        return signalled;
    }

    /// <summary>The trespass timers run on game time; the first that fires clears MVAR 17.</summary>
    private void AdvanceTrespassTimers(int ticks)
    {
        if (_trespassMap != CurrentMap)
        {
            // A load or an entry finds no timer: a switch left on would never go off, so it gets one full timer
            // (CE keeps the event in its saved queue and it fires within the 3 seconds: inference).
            _trespassTimers.Clear(); _trespassMap = CurrentMap;
            if (CurrentMap == KlamathDuntons.Map && ScriptVariable(IntVariableScope.Map, KlamathDuntons.AlarmVariable, CurrentMap) > 0)
                _trespassTimers.Add(KlamathTrespass.SignalTicks);
        }
        if (ticks <= 0 || _trespassTimers.Count == 0) return;
        bool fired = false;
        for (int i = _trespassTimers.Count - 1; i >= 0; i--)
        {
            if ((_trespassTimers[i] -= ticks) > 0) continue;
            _trespassTimers.RemoveAt(i);
            fired = true;
        }
        if (!fired) return;
        _scriptMapVars[(CurrentMap, KlamathDuntons.AlarmVariable)] = 0;
        TempleRevision++;
    }
}
