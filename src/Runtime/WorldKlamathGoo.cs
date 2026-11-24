using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public sealed record ToxicGooSpatial(int Sid, int Tile, int Elevation, int Radius);
public sealed record ToxicGooEvent(int Sid, int Damage, int? MessageId = null, bool BootsLost = false);
public sealed record ToxicGooResult(ToxicGooEvent[] Events, bool Lethal);
public sealed record SavedToxicGoo([property: JsonRequired] int Exposure, int? MutationDay, [property: JsonRequired] int BootsLost);

public sealed partial class WorldSession
{
    public const int RubberBootsPid = 262;
    private const int GooExposureGlobal = 132, GooDayGlobal = 133, GooStageGlobal = 193;
    private const int GooDamage = 2, GooMutationExposure = 30;
    private static readonly SavedToxicGoo NoGooEffects = new(0, null, 0);

    private SavedToxicGoo _goo = NoGooEffects;
    private GooEffects? _fightGoo;
    private IReadOnlyList<ToxicGooSpatial>? _gooSpatials;

    public IReadOnlyList<ToxicGooSpatial> ToxicGooSpatials => CurrentMap == PrologueWorldMap.ToxicCaves
        ? _gooSpatials ??= ReadGooSpatials(Current.Map) : Array.Empty<ToxicGooSpatial>();

    private static IReadOnlyList<ToxicGooSpatial> ReadGooSpatials(MapDocument map)
    {
        if (map.Prefix.Header.MapIndex != PrologueWorldMap.ToxicCaves || !KlamathGeckos.VerifiedMap(map)) return Array.Empty<ToxicGooSpatial>();
        var sids = map.ScriptBindings.Where(binding => binding.Index == 119 && binding.Program is
            { Path: "scripts/ktgoo.int", Size: 1018, Sha256: "240DEDAB4CB8267F4A4017F81FD358032FEFBF55FB211C1FAE0BDD0F751DDD2B" })
            .Select(binding => binding.Sid).ToHashSet();
        var spatials = map.ActiveScripts.Where(script => sids.Contains(script.Sid) && script.Sid >> 24 == 1 && script.TypeWords.Length == 2 && (script.Flags & 2) == 0)
            .Select(script => new ToxicGooSpatial(script.Sid, script.TypeWords[0] & 0x3FFFFFF, (script.TypeWords[0] >> 29) & 7, script.TypeWords[1]))
            .ToArray();
        return spatials.Length == 27 ? Array.AsReadOnly(spatials) : Array.Empty<ToxicGooSpatial>();
    }

    /// <summary>Run the verified spatials on a hex just entered by walking. A lethal step is reported without committing it.</summary>
    public ToxicGooResult EnterGooHex(ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (InCombat || OnWorldMap || ToxicGooSpatials.Count == 0) return new(Array.Empty<ToxicGooEvent>(), false);
        var effects = new GooEffects(_goo);
        ToxicGooEvent[] events = GooStep(effects, Location.Elevation, Location.Hex, PlayerStats(), WornArmor()?.Pid, GameTime, random);
        int damage = events.Sum(e => e.Damage);
        if (damage > 0 && damage >= HitPoints) return new(events, true);
        ApplyGooEffects(effects);
        _playerDamage += damage;
        return new(events, false);
    }

    private ToxicGooEvent[] GooStep(GooEffects effects, int elevation, int hex, DerivedCombatStats stats, int? armor, long gameTime, ICombatRandom random)
    {
        var events = new List<ToxicGooEvent>();
        foreach (ToxicGooSpatial spatial in ToxicGooSpatials)
        {
            if (spatial.Elevation != elevation || FalloutGrid.Distance(spatial.Tile, hex) > spatial.Radius) continue;
            // The last pair protects on the spatial that consumes it. An overlapping spatial can hurt on the same step.
            if (Carried.FirstOrDefault(item => item.Source.Header.Pid == RubberBootsPid
                && item.Quantity > effects.Boots.GetValueOrDefault((item.Map, item.OwnerKey, item.Source.Key))) is { } boots)
            {
                if (random.Between(1, 100) < 2)
                {
                    var key = (boots.Map, boots.OwnerKey, boots.Source.Key);
                    effects.Boots[key] = effects.Boots.GetValueOrDefault(key) + 1;
                    effects.State = effects.State with { BootsLost = effects.State.BootsLost + 1 };
                    events.Add(new(spatial.Sid, 0, MessageId: 130, BootsLost: true));
                }
                else events.Add(new(spatial.Sid, 0));
                continue;
            }

            if (armor is 3 or 232 or 348 or 349 or 554) continue;
            int? message = null;
            if (effects.State.MutationDay == null)
            {
                int exposure = effects.State.Exposure + GooDamage;
                effects.State = effects.State with { Exposure = exposure,
                    MutationDay = exposure >= GooMutationExposure ? (int)(gameTime / CriticalRules.TicksPerDay) : null };
                message = exposure >= GooMutationExposure ? 150 : exposure > 14 ? 140 : 110;
            }
            // CE actionDamage subtracts plasma DT then truncates the DR reduction; script exposure precedes both.
            int damage = Math.Max(0, GooDamage - stats.Threshold(DamageType.Plasma));
            damage -= damage * stats.Resistance(DamageType.Plasma) / 100;
            if (damage > 0 || message.HasValue) events.Add(new(spatial.Sid, damage, message));
        }
        return events.ToArray();
    }

    private sealed class GooEffects(SavedToxicGoo initial)
    {
        internal SavedToxicGoo State { get; set; } = initial;
        internal Dictionary<(int Map, string Owner, string Item), int> Boots { get; } = new();
    }

    private bool GooBootsAvailable(GooEffects? effects) => effects == null || effects.Boots.All(entry =>
        _areas[entry.Key.Map].Items.Carried.Any(item => item.OwnerKey == entry.Key.Owner && item.Source.Key == entry.Key.Item && item.Quantity >= entry.Value));

    private void ApplyGooEffects(GooEffects? effects)
    {
        if (effects == null) return;
        foreach (var (key, quantity) in effects.Boots)
            if (_areas[key.Map].Items.ConsumeCarried(key.Owner, key.Item, quantity) != ItemUseStatus.Ready)
                throw new InvalidOperationException("Checked Rubber Boots could not be consumed by toxic goo.");
        _goo = effects.State;
    }

    private int? ToxicGooGlobal(int index) => index switch
    {
        GooExposureGlobal => _goo.Exposure,
        GooDayGlobal => _goo.MutationDay ?? 0,
        GooStageGlobal => _goo.MutationDay.HasValue ? 1 : 0,
        _ => null,
    };

    private void RestoreToxicGoo(SavedToxicGoo? goo)
    {
        if (goo == null) return;
        if (!_areas.TryGetValue(PrologueWorldMap.ToxicCaves, out var cave) || ReadGooSpatials(cave.Map).Count == 0
            || goo.BootsLost < 0 || goo.Exposure is < 0 or > GooMutationExposure || goo.Exposure % GooDamage != 0
            || goo.Exposure == 0 && goo.BootsLost == 0 || (goo.Exposure == GooMutationExposure) != goo.MutationDay.HasValue
            || goo.MutationDay is int day && (day < 0 || day > GameTime / CriticalRules.TicksPerDay))
            throw new InvalidDataException("Checkpoint toxic goo state does not match a verified cave exposure.");
        _goo = goo;
    }

    private void ValidateGooBoots()
    {
        long consumed = _areas.Values.Sum(area => area.Items.CaptureConsumed()
            .Where(row => area.Items.Source(row.OwnerKey, row.ItemKey)?.Header.Pid == RubberBootsPid).Sum(row => (long)row.Quantity));
        if (consumed != _goo.BootsLost) throw new InvalidDataException("Checkpoint Rubber Boots wear differs from the toxic goo state.");
    }
}
