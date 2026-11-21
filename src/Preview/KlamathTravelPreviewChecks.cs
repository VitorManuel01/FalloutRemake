using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _klamathTest;

    /// <summary>
    /// KLA-001 in the Godot presentation (--klamath-test, starting in Klamath Downtown): the Mall exit grid on foot, a click on
    /// the Mall manhole that walks next to it and climbs down into the Rat Caves, the elevation-0 ladder down to elevation 2 on
    /// the same map and back, up to the Mall and back to Downtown, all on foot: the Mall's template doors are opened and the
    /// locked ksmalldr picked on the way. The map, elevation and hex shown follow the runtime each time.
    /// </summary>
    private async Task CheckKlamathTravel()
    {
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        Assert(_campaign!.CurrentMap == PrologueWorldMap.Downtown, "The Klamath check did not start in Downtown.");
        if (_walkMode) ToggleWalkMode();
        void Arrived(int map, int elevation, string leg)
        {
            Assert(_campaign!.CurrentMap == map && _elevation == elevation && _campaign.Location.Elevation == elevation
                && _walker!.CurrentHex == _campaign.Location.Hex, $"{leg}: shown map {_campaign.CurrentMap}/{_elevation} hex {_walker?.CurrentHex}, runtime {_campaign.Location}.");
        }
        void Exit(int to)
        {
            RequestWalk(ClosestExitTo(to)); _walker!.Advance(2000); UpdateWalkerPosition(); UseExit();
        }
        async Task Climb(int tile, string leg)
        {
            var ladder = _campaign!.Ladders.Single(l => l.Header.Tile == tile);
            var obj = _layout!.Objects.Single(o => o.Source.Key == ladder.Key);
            Assert(FriendlyCanInteract(obj), $"{leg}: the ladder is not usable by a click.");
            int map = _campaign.CurrentMap, elevation = _elevation;
            Assert(FriendlyTalkApproach(obj) != null, $"{leg}: no hex next to the ladder is reachable from {_walker!.CurrentHex}.");
            BeginFriendlyInteraction(obj);
            for (int i = 0; i < 40 && _campaign.CurrentMap == map && _elevation == elevation; i++)
            { _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1); }
        }

        async Task OpenDoor(int tile)
        {
            // Walk next to the door, pick it when map_enter locked it (Lockpick forced to success; the roll is the skill
            // system's own test), then open it with the HUD's door use.
            var door = _layout!.Objects.Single(o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == tile && o.Source.Header.Elevation == _elevation);
            string key = door.Source.Key;
            int? approach = ClosestDoorApproach(door, _navigation!.ReachableFrom(_walker!.CurrentHex), _navigation);
            Assert(approach != null, $"No reachable hex next to the door at {tile}.");
            RequestWalk(approach!.Value); _walker.Advance(2000); UpdateWalkerPosition(); await Frames(1);
            if (_doors!.Get(key)!.IsLocked)
            {
                int xp = _campaign!.Experience;
                var pick = _doors.UseLockpick(key, _walker.CurrentHex, _elevation, false, _ => SkillRollOutcome.Success);
                Assert(pick.Status == DoorUseStatus.Ready && _campaign.Experience > xp && !_doors.Get(key)!.IsLocked, $"The template lock at {tile} was not picked ({pick.Status}).");
            }
            Assert(UseDoor(key) == DoorUseStatus.Ready, $"The door at {tile} did not open.");
            for (int i = 0; i < 120 && IsDoorAnimating(key); i++) await Frames(1);
            RefreshReachability();
            Assert(_doors.Get(key)!.IsOpen, $"The door at {tile} is not open.");
        }

        Exit(PrologueWorldMap.Mall); await Frames();
        Arrived(PrologueWorldMap.Mall, 0, "Downtown→Mall");
        // On foot to the manhole (the RPU route of --klamath-travel-report): an unscripted door, two zimtldor and the locked ksmalldr.
        int startXp = _campaign!.Experience;
        foreach (int tile in new[] { 21306, 22100, 21496, 18090 }) await OpenDoor(tile);
        Assert(_campaign.Experience == startXp + 45, $"Picking ksmalldr gave {_campaign.Experience - startXp} XP, not 45.");
        await Climb(10690, "manhole");
        Arrived(PrologueWorldMap.RatCaves, 0, "manhole→Rat Caves");
        Assert(_campaign!.Location == new ActorLocation(PrologueWorldMap.RatCaves, 0, 16948, 3), $"The manhole left the dude at {_campaign.Location}.");
        await Climb(20090, "Rat Caves ladder down");
        Arrived(PrologueWorldMap.RatCaves, 2, "Rat Caves 0→2");
        await Climb(18712, "Rat Caves ladder up");
        Arrived(PrologueWorldMap.RatCaves, 0, "Rat Caves 2→0");
        await Climb(16748, "Rat Caves ladder to the Mall");
        Arrived(PrologueWorldMap.Mall, 0, "Rat Caves→Mall");
        Assert(_campaign.Location.Hex == 11092, $"The Rat Caves ladder came up at {_campaign.Location}.");
        Exit(PrologueWorldMap.Downtown); await Frames();
        Arrived(PrologueWorldMap.Downtown, 0, "Mall→Downtown");
        Assert(_campaign.EnteredMaps.SequenceEqual(new[] { 9, 10, 11 }) && _campaign.KlamathEntranceOpen(PrologueWorldMap.Mall),
            "The visits did not open the Mall entrance.");
        GD.Print($"KLA001_TRAVEL_OK: Downtown→Mall on foot through 4 doors (ksmalldr picked, +45 XP), manhole→Rat Caves, ladders 0→2→0, back to the Mall and Downtown.");
    }
}
