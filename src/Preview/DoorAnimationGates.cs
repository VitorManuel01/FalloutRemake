using System.Linq;
using System.Collections.Generic;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _doorAnimationWasPlaying;
    private bool IsDoorAnimating(string key) => _kitDoors.TryGetValue(key, out var door)
        && door.Player.IsPlaying() && door.Player.CurrentAnimation == KitDoorClip;
    private bool PathWaitsForOpeningDoor(IEnumerable<int> path) => _kitDoors.Values.Any(door => door.Open == true
        && IsDoorAnimating(door.Door.Source.Key) && path.Contains(door.Door.Source.Header.Tile));
    private bool WalkWaitsForOpeningDoor() => _walker != null && PathWaitsForOpeningDoor(_walker.RemainingRoute);
    private void RefreshDoorAnimationGates()
    {
        bool playing = _kitDoors.Keys.Any(IsDoorAnimating);
        if (playing != _doorAnimationWasPlaying) { _doorAnimationWasPlaying = playing; RefreshDoorAction(); }
    }
}
