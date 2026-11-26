using System;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // The creatures' wandering draws from its own stream; the checks seed it for repeatable runs.
    private ICombatRandom _wanderRandom = new SeededCombatRandom((ulong)DateTime.UtcNow.Ticks);
    // A wanderer moved on this elevation: the walker's graph is rebuilt before the next route (never mid-route).
    private bool _navigationStale;

    // Hexes the walking actor is about to enter; wanderers avoid them, so a route in progress never runs into a creature.
    private int[] ReservedForWalker() => _walker is { Moving: true } walker && _travel != null && _elevation == _travel.Location.Elevation
        ? walker.RemainingRoute.Prepend(walker.CurrentHex).ToArray() : Array.Empty<int>();

    private void ShowWanderers(string[] keys)
    {
        if (_campaign == null || _layout == null || keys.Length == 0) return;
        System.Collections.Generic.HashSet<string>? movedSet = keys.Length > 1 ? new System.Collections.Generic.HashSet<string>(keys, StringComparer.Ordinal) : null;
        string singleKey = keys[0];
        bool reselect = false, refilter = false;
        PreviewObject[] prev = _layout.Objects;
        var next = new PreviewObject[prev.Length];
        for (int i = 0; i < prev.Length; i++)
        {
            PreviewObject obj = prev[i];
            string key = obj.Source.Key;
            bool match = movedSet != null ? movedSet.Contains(key) : key == singleKey;
            if (!match) { next[i] = obj; continue; }
            MapObject root = _campaign.Current.Map.FindObject(key) ?? obj.Source;
            MapObject effective = _campaign.EffectiveObject(_campaign.CurrentMap, root);
            PreviewObject updated = ProjectPreviewObject(obj, effective, _layout.Origin);
            refilter |= updated.Hidden != obj.Hidden;
            if (effective.Header.Elevation == _elevation) _navigationStale = true;
            if (_bodies.TryGetValue(key, out StaticBody3D? body))
                body.Position = Point(updated.Position, Dimensions(PreviewKind.Critter).Y / 2);
            reselect |= _selected?.Source.Key == key;
            next[i] = updated;
        }
        _layout = _layout with { Objects = next };
        if (reselect) SelectObject(_layout.Objects.Single(o => o.Source.Key == _selected!.Source.Key));
        if (refilter) ApplyFilters();
        // A creature that walked into view may now see a standing actor: look again on the next frame.
        _encounterCheckedHex = -1;
    }

    private void RebuildWalkerNavigation()
    {
        if (!_navigationStale || _doors == null || _walker == null) return;
        _navigationStale = false;
        _navigation = _doors.Navigation(_elevation);
        if (_walker.Moving)
        {
            _walker.UpdateNavigation(_navigation);
            RefreshReachability();
            return;
        }
        int current = _walker.CurrentHex;
        _walker = new HexWalker(_navigation, current);
        RefreshReachability(); UpdateWalkerPosition();
    }
}
