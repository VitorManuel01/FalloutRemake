using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;

namespace FalloutRemake.Runtime.Combat;

/// <summary>
/// Backlog #19 (live world during combat): map critters outside the fight that keep walking while it runs. The fight's
/// navigation is fixed when it opens, so a bystander that moves carries its original blocker along: it no longer blocks the
/// hex it left and stands on the hex it reached (or nowhere, once a trap killed it). A bystander that joins the fight is a
/// combatant from then on and is tracked by its live state instead.
/// </summary>
internal sealed class CombatBystanders
{
    private readonly HexNavigation _navigation;
    private readonly Dictionary<string, (int Hex, HexBlocker? Blocker)> _moved = new(StringComparer.Ordinal);

    public CombatBystanders(HexNavigation navigation) => _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

    public bool Moved(string key) => _moved.ContainsKey(key);

    /// <summary>Records that the bystander <paramref name="key"/> walked from <paramref name="fromHex"/> to <paramref name="toHex"/> (-1: gone).</summary>
    public void Relocate(string key, int fromHex, int toHex)
    {
        ArgumentNullException.ThrowIfNull(key);
        HexBlocker? blocker = _moved.TryGetValue(key, out var known) ? known.Blocker
            : HexNavigation.Valid(fromHex) ? _navigation.BlockersAt(fromHex).FirstOrDefault(b => b.Key == key) : null;
        _moved[key] = (toHex, blocker);
    }

    /// <summary>The moved bystanders standing on <paramref name="hex"/>, other than those now in the fight.</summary>
    public IEnumerable<HexBlocker> BlockersAt(int hex, IReadOnlySet<string> fighters) =>
        _moved.Where(p => p.Value.Hex == hex && p.Value.Blocker != null && !fighters.Contains(p.Key)).Select(p => p.Value.Blocker!);

    public bool CritterAt(int hex, IReadOnlySet<string> fighters) =>
        _moved.Any(p => p.Value.Hex == hex && !fighters.Contains(p.Key));
}
