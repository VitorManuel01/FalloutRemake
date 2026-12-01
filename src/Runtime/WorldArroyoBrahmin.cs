using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>A village brahmin of a map lying down after a drink (optional, inside v14).</summary>
public sealed record SavedLyingCritter(int Map, string Key);

/// <summary>
/// acbrahmn use_obj_on_p_proc (RPU and Vanilla): alcohol (Vanilla Beer 124 and Booze 125; the RPU adds Gamma Gulp Beer 310,
/// Roentgen Rum 311, Rot Gut 469 and Bottle of wine 542) given to a village brahmin:
/// <code>if (obj_pid(obj_being_used_with) in DRINKS) { script_overrides; item = obj_being_used_with;
///   rm_obj_from_inven(source_obj, item); destroy_object(item);
///   if (not (critter_state(self) bwand 2)) { reg_anim_clear(self); reg_anim_begin;
///     reg_anim_animate(self, ANIM_HIT_FROM_BACK, -1); reg_anim_animate(self, ANIM_FALL_FRONT, 5);
///     reg_anim_animate(self, ANIM_FALL_FRONT_SF, -1); reg_anim_end; critter_injure(self, 2); } }</code>
/// CE (verified in its source): rm_obj_from_inven removes one unit (itemRemove(owner, item, 1) leaves a copy of the rest in
/// the inventory) and destroy_object then destroys only that detached unit; critter_injure keeps only the crippling bits, so
/// it does nothing here; critter_state reports prone from the art (ANIM_FALL_BACK_SF..ANIM_FALL_FRONT_SF). The brahmin
/// therefore drinks one unit and lies on its last frame, which stops its stroll (timed_event_p_proc checks the prone bit). The
/// RPU map_enter_p_proc stands it up again on an entry that is not a load (animate_stand_obj); the Vanilla one has no such
/// branch, so there it stays down.
/// </summary>
public static class ArroyoBrahminDrink
{
    private const int Any = ArroyoHostilityProfile.Any;
    private static readonly (ushort, int?)[] Head = { (0x802B, null), (0xC001, 0), (0xC001, Any) };
    private static readonly (ushort, int?)[] FirstDrink = { (0x80C0, null), (0x8100, null), (0xC001, Any), (0x8033, null) };
    private static readonly (ushort, int?)[] MoreDrink = { (0x80C0, null), (0x8100, null), (0xC001, Any), (0x8033, null), (0x803F, null) };

    private static (ushort, int?)[] Tail(bool negatedOne)
    {
        (ushort, int?)[] minusOne = negatedOne ? new (ushort, int?)[] { (0xC001, 1), (0x8046, null) } : new (ushort, int?)[] { (0xC001, -1) };
        return new (ushort, int?)[]
        {
            (0x802F, null), (0x80B9, null), (0x80C0, null), (0xC001, 0), (0x8031, null), (0x80BD, null), (0x80C0, null), (0x80D9, null),
            (0xC001, 0), (0x8032, null), (0x80F4, null), (0xC001, Any), (0x80BC, null), (0x80FB, null), (0xC001, 2), (0x8040, null),
            (0xC001, 0), (0x8033, null), (0x802F, null), (0xC001, 2), (0x80BC, null), (0x810E, null), (0xC001, 1), (0xC001, 1), (0x810E, null),
            (0x80BC, null), (0xC001, 14),
        }.Concat(minusOne).Concat(new (ushort, int?)[]
        {
            (0x810F, null), (0x80BC, null), (0xC001, 20), (0xC001, 5), (0x810F, null), (0x80BC, null), (0xC001, 48),
        }).Concat(minusOne).Concat(new (ushort, int?)[]
        {
            (0x810F, null), (0xC001, 3), (0xC001, 0), (0x810E, null), (0x80BC, null), (0xC001, 2), (0x8127, null), (0xC001, 0), (0x800D, null),
        }).ToArray();
    }

    /// <summary>The drinks the verified use_obj_on_p_proc accepts, or null when its bytecode differs.</summary>
    public static int[]? Verify(IntProgram program)
    {
        if (program.Procedures.FirstOrDefault(p => p.Name == "use_obj_on_p_proc") is not { } proc
            || ArroyoHostilityProfile.Match(program, proc.BodyOffset, Head) is not { } head) return null;
        int at = head[^1].Offset + head[^1].Length;
        if (ArroyoHostilityProfile.Match(program, at, FirstDrink) is not { } first) return null;
        var drinks = new List<int> { first[2].OperandBits!.Value };
        at = first[^1].Offset + first[^1].Length;
        while (ArroyoHostilityProfile.Match(program, at, MoreDrink) is { } more)
        {
            drinks.Add(more[2].OperandBits!.Value);
            at = more[^1].Offset + more[^1].Length;
        }
        return ArroyoHostilityProfile.Match(program, at, Tail(false)) != null || ArroyoHostilityProfile.Match(program, at, Tail(true)) != null
            ? drinks.ToArray() : null;
    }

    /// <summary>Its map_enter_p_proc stands a prone brahmin up (animate_stand_obj, RPU).</summary>
    public static bool StandsOnEntry(IntProgram program)
    {
        if (program.Procedures.FirstOrDefault(p => p.Name == "map_enter_p_proc") is not { } proc) return false;
        int next = program.Procedures.Where(p => p.BodyOffset > proc.BodyOffset).Select(p => p.BodyOffset).DefaultIfEmpty(int.MaxValue).Min();
        return program.Instructions.Any(i => i.Offset >= proc.BodyOffset && i.Offset < next && i.Opcode == 0x80CC);
    }
}

public sealed partial class WorldSession
{
    private readonly HashSet<(int Map, string Key)> _lyingBrahmins = new();
    // Presentation only: the brahmins given a drink since the presentation last looked (it plays the stagger and lying down).
    private readonly List<string> _brahminDrinks = new();

    /// <summary>A brahmin of the current map lies down after a drink (it does not stroll; see <see cref="ArroyoBrahminDrink"/>).</summary>
    public bool BrahminLying(string key) => _lyingBrahmins.Contains((CurrentMap, key)) && !IsDefeated(CurrentMap, key);

    /// <summary>The brahmins of the current map given a drink since the last call (the presentation plays the fall).</summary>
    public string[] TakeBrahminDrinks()
    {
        string[] drinks = _brahminDrinks.ToArray();
        _brahminDrinks.Clear();
        return drinks;
    }

    /// <summary>A brahmin whose verified use_obj_on_p_proc takes drinks: Arroyo's acbrahmn or Klamath's (<see cref="KlamathBrahmins"/>).</summary>
    private (MapObject Brahmin, int[] Drinks, bool StandsOnEntry)? BrahminDrinking(int map, string key)
    {
        if (!_areas.TryGetValue(map, out var area) || area.Map.AllObjects.FirstOrDefault(o => o.Key == key) is not { } source) return null;
        if (ArroyoBrahminProgram(map, source) is { } program)
            return ArroyoBrahminDrink.Verify(program) is { } drinks ? (EffectiveObject(map, source), drinks, ArroyoBrahminDrink.StandsOnEntry(program)) : null;
        return KlamathBrahmin(map, source) is { Program: var klamath }
            ? (EffectiveObject(map, source), KlamathBrahmins.Drinks, ArroyoBrahminDrink.StandsOnEntry(klamath)) : null;
    }

    /// <summary>The dude uses a carried item on a brahmin (CE actionUseItemOn, its use_obj_on_p_proc).</summary>
    private SceneryItemUse GiveBrahminDrink(CarriedItem item, (MapObject Brahmin, int[] Drinks, bool StandsOnEntry) feeding)
    {
        string key = feeding.Brahmin.Key;
        if (IsDefeated(CurrentMap, key)) return new(SceneryItemUseStatus.NoScript, Array.Empty<string>());
        // Not one of its drinks: the script does not override, and the engine's default use of a misc item on a critter does nothing here.
        if (!feeding.Drinks.Contains(item.Source.Header.Pid)) return new(SceneryItemUseStatus.Unsupported, Array.Empty<string>());
        if (!_areas[item.Map].Items.TakeForScript(item.Source.Key, 1)) return new(SceneryItemUseStatus.NoItem, Array.Empty<string>());
        if (_lyingBrahmins.Add((CurrentMap, key))) _brahminDrinks.Add(key);
        TempleRevision++;
        return new(SceneryItemUseStatus.Ready, Array.Empty<string>());
    }

    /// <summary>RPU map_enter_p_proc on an entry (not a load): the brahmins lying on this map stand up (Arroyo and Klamath).</summary>
    private void EnterArroyoBrahmins()
    {
        foreach (var lying in _lyingBrahmins.Where(l => l.Map == CurrentMap).ToArray())
            if (BrahminDrinking(lying.Map, lying.Key) is not { } feeding || feeding.StandsOnEntry) _lyingBrahmins.Remove(lying);
    }

    /// <summary>A blow plays the brahmin's hit animation: it no longer lies on its last frame.</summary>
    private void StandHitBrahmin(int map, string key) => _lyingBrahmins.Remove((map, key));

    // A brahmin killed while lying is no longer drawn lying (BrahminLying); it is not saved either.
    private SavedLyingCritter[]? CaptureLyingBrahmins() => _lyingBrahmins.All(l => IsDefeated(l.Map, l.Key)) ? null
        : _lyingBrahmins.Where(l => !IsDefeated(l.Map, l.Key)).OrderBy(l => l.Map).ThenBy(l => l.Key, StringComparer.Ordinal).Select(l => new SavedLyingCritter(l.Map, l.Key)).ToArray();

    private void RestoreLyingBrahmins(SavedLyingCritter[]? saved)
    {
        _lyingBrahmins.Clear(); _brahminDrinks.Clear();
        foreach (SavedLyingCritter row in saved ?? Array.Empty<SavedLyingCritter>())
        {
            if (row.Key == null || BrahminDrinking(row.Map, row.Key) == null || IsDefeated(row.Map, row.Key) || !_lyingBrahmins.Add((row.Map, row.Key)))
                throw new InvalidDataException("Checkpoint lying brahmin is not a verified living brahmin.");
        }
    }
}
