using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// Cameron's critter_p_proc (actemvil.int, RPU @2496 and Vanilla @4328, verified by <see cref="TempleNpcDepartureProfile.Greets"/>):
/// <code>if (LVAR 15 == 0 and tile_distance_objs(dude_obj, self_obj) &lt; 6 and cur_map_index == 3) { set_local_var(15, 1); dialogue_system_enter; }</code>
/// CE runs critter_p_proc out of combat and dialogue for every critter script of the map, whatever its elevation, and
/// tile_distance_objs ignores elevation. The earlier branches of the same chain (the duel's attack, a caught theft, RPU's
/// GVAR 7) do not apply before the trial. LVAR 15 lives in the map's script locals (saved with the dialogue scripts), so
/// the talk opens once; an old save that passed the trial without it never reopens it.
/// </summary>
public sealed partial class WorldSession
{
    private TempleNpcDepartureProfile? _greetingProfile;
    private bool _greetingProfileRead;
    private string? _cameronGreetingRequest;

    /// <summary>Cameron's dialogue_system_enter: the key whose talk should open now (the presentation opens it).</summary>
    public string? CameronGreetingRequest => _cameronGreetingRequest is { } key && CurrentMap == 3 && !InCombat ? key : null;

    public string? TakeCameronGreetingRequest()
    {
        string? key = CameronGreetingRequest;
        _cameronGreetingRequest = null;
        return key;
    }

    private void UpdateCameronGreeting()
    {
        if (CurrentMap != 3 || InCombat || _talk != null || _cameronGreetingRequest != null || ScriptProfile() == null
            || _templeProgress != null || _duelOutcome != TempleDuelOutcome.None || !_areas.TryGetValue(3, out WorldArea? area)) return;
        if (!_greetingProfileRead)
        {
            _greetingProfileRead = true;
            try { _greetingProfile = _templeProfile?.Invoke(area.Map) is { Greets: true } verified && verified.Matches(area.Map) ? verified : null; }
            catch (System.IO.InvalidDataException) { _greetingProfile = null; }
        }
        if (_greetingProfile is not { } profile) return;
        MapObject? source = area.Map.AllObjects.FirstOrDefault(o => o.Key == profile.ActorKey);
        if (source == null || IsDefeated(3, source.Key)) return;
        MapObject cameron = EffectiveObject(3, source);
        if ((cameron.Header.Flags & HexNavigation.Hidden) != 0 || !HexNavigation.Valid(cameron.Header.Tile)) return;
        if (LocalBlock(3, source.Header.Sid) is not { Length: > TempleNpcDepartureProfile.GreetingVariable } locals
            || locals[TempleNpcDepartureProfile.GreetingVariable] != 0) return;
        if (FalloutGrid.Distance(Location.Hex, cameron.Header.Tile) >= TempleNpcDepartureProfile.GreetingDistance) return;
        int[] updated = locals.ToArray();
        updated[TempleNpcDepartureProfile.GreetingVariable] = 1;
        _scriptLocals[(3, source.Header.Sid)] = updated;
        TempleRevision++;
        _cameronGreetingRequest = source.Key;
    }
}
