using System.Collections.Generic;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed partial class WorldSession
{
    private static readonly HashSet<int> WildEnemyPids = new()
    {
        0x01000050, // Little Gecko
        0x01000051, // Tough Lil Gecko
        0x01000053, // Golden Gecko
        0x01000056, // Tough Golden Gecko
    };

    /// <summary>
    /// Living non-ally critter that should receive a red enemy outline when ALT highlight is held
    /// (encounter creatures, wild predators such as geckos, or NPCs currently hostile via scripts).
    /// </summary>
    public bool IsEnemyHighlightTarget(int map, MapObject critter)
    {
        if (IsCorpse(map, critter.Key)) return false;
        if (critter.State.TryGetValue("hp", out int hp) && hp <= 0) return false;
        if ((critter.Header.Flags & HexNavigation.Hidden) != 0) return false;
        if (_companionEquipment.ContainsKey((map, critter.Key))) return false;
        if (critter.State.GetValueOrDefault("team", 1) == 0) return false;
        if (HostileCritter(map, critter)) return true;
        if (WildEnemyPids.Contains(critter.Header.Pid)) return true;
        if (SpawnedCritter(map, critter.Key) is { Unscripted: false }) return true;
        return false;
    }
}
