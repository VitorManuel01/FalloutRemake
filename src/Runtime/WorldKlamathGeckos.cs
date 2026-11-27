using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

internal static class KlamathGeckos
{
    internal const int Team = 49, Packet = 26;
    private const int Little = 0x01000050, Tough = 0x01000051, Golden = 0x01000053;

    internal enum Script { Other, Gecko, LittleGecko }

    internal static bool VerifiedMap(MapDocument map) => (map.Prefix.Header.MapIndex, map.Source) switch
    {
        (PrologueWorldMap.ToxicCaves, { Path: "maps/klatoxcv.map", Sha256: "233118CB446DB13340ED3C421EE908FE6E639CF5985A5ED682C606F99C795D5C" }) => true,
        (PrologueWorldMap.TrappingCaves, { Path: "maps/klatrap.map", Sha256: "B42F587D68216334A9F3D5FC00DDAF7A65957736F5CA48DBD057E64E0541CA07" }) => true,
        _ => false,
    };

    // Both map_enter_p_proc bodies set team 49 and AI 26. Only zcgecko has the exposure branch.
    internal static Script Role(MapDocument map, MapObject actor)
    {
        if (actor.Header.Pid is not (Little or Tough or Golden) || !VerifiedMap(map)) return Script.Other;
        return map.ScriptBindings.FirstOrDefault(binding => binding.Sid == actor.Header.Sid)?.Program switch
        {
            { Path: "scripts/zcgecko.int", Size: 1432, Sha256: "69FD75D646DF4D33F15597D66EE2D0809EF1F77394E5E1072A08A338858BEE8D" } => Script.Gecko,
            { Path: "scripts/zclgecko.int", Size: 1158, Sha256: "124FEF034972964E65C76236EAA9FE1B26C802777B7CAB30A4059FCAF19FF20A" } => Script.LittleGecko,
            _ => Script.Other,
        };
    }

    internal static int PeltPid(MapObject actor) => actor.Header.Pid == Golden ? 277 : 276;
}

public sealed record SavedKlamathGeckoPelt([property: JsonRequired] int Map, [property: JsonRequired] string Key);

public sealed partial class WorldSession
{
    private readonly HashSet<(int Map, string Key)> _klamathGeckoPelts = new();
    private int _radiation;
    public int Radiation => _radiation;

    private KlamathGeckos.Script KlamathGecko(int map, MapObject actor) =>
        map is PrologueWorldMap.ToxicCaves or PrologueWorldMap.TrappingCaves && _areas.TryGetValue(map, out var area)
            ? KlamathGeckos.Role(area.Map, actor) : KlamathGeckos.Script.Other;

    private MapObject? KlamathGeckoSource(int map, string key) => _areas.TryGetValue(map, out var area) && KlamathGeckos.VerifiedMap(area.Map)
        ? area.Map.AllObjects.FirstOrDefault(actor => actor.Key == key && KlamathGeckos.Role(area.Map, actor) != KlamathGeckos.Script.Other)
        : null;

    private void BeginKlamathGeckoCombat(CombatSession fight, MapDocument map)
    {
        if (!KlamathGeckos.VerifiedMap(map)) return;
        var irradiating = map.AllObjects.Where(actor => KlamathGeckos.Role(map, actor) == KlamathGeckos.Script.Gecko)
            .Select(actor => actor.Key).ToHashSet(StringComparer.Ordinal);
        int level = Level;
        fight.ScriptedPlayerExposure = (attacker, target) =>
        {
            if (!irradiating.Contains(attacker.Id) || fight.Random.Between(1, 10) <= target.Stats.Special.Luck - 1) return 0;
            // zcgecko rolls the base amount first, then replaces it in town 2 (Trapping) or 23 (Toxic).
            fight.Random.Between(1, level * 3);
            int dose = fight.Random.Between(0, 1);
            // KLA-001 slice 31: Rad-X taken in the fight raises the resistance at once.
            int resistance = FightRadiationResistance(fight);
            return dose - resistance * dose / 100;
        };
    }

    private void RunKlamathGeckoDeath(int map, string key)
    {
        if (IsDefeated(map, key) && KlamathGeckoSource(map, key) is { } body && Sheet.Perks.Has(Perk.GeckoSkinning))
            InstallKlamathGeckoPelt(map, body);
    }

    private bool InstallKlamathGeckoPelt(int map, MapObject body)
    {
        if (ItemPrototype(map, KlamathGeckos.PeltPid(body)) is not { Type: 0 } proto || !_klamathGeckoPelts.Add((map, body.Key))) return false;
        var pelt = SpawnedItem($"{body.Key}:pelt", map, proto);
        _areas[map].Items.InstallCorpseItem(body, pelt, proto);
        return true;
    }

    private SavedKlamathGeckoPelt[]? CaptureKlamathGeckoPelts() => _klamathGeckoPelts.Count == 0 ? null : _klamathGeckoPelts
        .OrderBy(row => row.Map).ThenBy(row => row.Key, StringComparer.Ordinal).Select(row => new SavedKlamathGeckoPelt(row.Map, row.Key)).ToArray();

    private void RestoreKlamathGeckoPelts(SavedKlamathGeckoPelt[]? saved)
    {
        if (saved == null) return;
        if (saved.Length == 0 || saved.Length > _defeated.Count || !Sheet.Perks.Has(Perk.GeckoSkinning))
            throw new InvalidDataException("Checkpoint gecko pelts need the skinning perk and their original corpses.");
        foreach (SavedKlamathGeckoPelt row in saved)
            if (row?.Key == null || !IsDefeated(row.Map, row.Key) || KlamathGeckoSource(row.Map, row.Key) is not { } body
                || !InstallKlamathGeckoPelt(row.Map, body))
                throw new InvalidDataException("Checkpoint gecko pelt does not match a unique source corpse and prototype.");
    }

    private void ResetKlamathGeckos()
    {
        foreach (var (map, key) in _klamathGeckoPelts) _areas[map].Items.RemoveCorpseItemOwner(key);
        _klamathGeckoPelts.Clear();
        _radiation = 0;
    }
}
