using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private async Task WalkPrologueToArroyoBridge()
    {
        var world = _campaign!;
        AssertPrl04(world.CurrentMap == 3 && world.Location.Elevation == 0, "The full prologue must start at the Temple entrance.");
        if (!_walkMode) ToggleWalkMode();

        void Walk(int hex)
        {
            if (_walker!.CurrentHex == hex) return;
            AssertPrl04(RequestWalk(hex).Status == RouteStatus.Ready, $"No route to original hex {hex} on {world.Location}.");
            CompleteReadabilityWalk();
            AssertPrl04(world.Location.Hex == hex, $"Walking did not reach {hex}.");
        }

        int AdjacentTo(PreviewObject obj)
        {
            var reach = _navigation!.ReachableFrom(_walker!.CurrentHex);
            return Enumerable.Range(0, 6).Select(direction => FalloutGrid.Neighbor(obj.Source.Header.Tile, direction))
                .Where(hex => hex.HasValue && reach.Distance(hex.Value) >= 0 && !_navigation.IsExit(hex.Value))
                .Select(hex => hex!.Value).OrderBy(reach.Distance).First();
        }

        void TakeTempleExit(int elevation)
        {
            var reach = _navigation!.ReachableFrom(_walker!.CurrentHex);
            int[] exits = _layout!.Objects.Where(obj => obj.Kind == PreviewKind.Exit
                    && obj.Source.State.GetValueOrDefault("destinationMap", -99) == 3
                    && obj.Source.State.GetValueOrDefault("destinationElevation", -1) == elevation)
                .Select(obj => obj.Source.Header.Tile).ToArray();
            int hex = exits.Where(tile => reach.Distance(tile) >= 0).OrderBy(reach.Distance).FirstOrDefault(-1);
            AssertPrl04(hex >= 0, $"Stairs to {elevation} from {world.Location} are unreachable.");
            Walk(hex);
            UseExit();
            AssertPrl04(world.Location.Map == 3 && world.Location.Elevation == elevation, $"Temple exit did not reach elevation {elevation}.");
        }

        Walk(24508);
        var first = _layout!.Objects.Single(obj => obj.Source.Offset == FirstDoorOffset);
        AssertPrl04(UseDoor(first.Source.Key) == DoorUseStatus.Ready, "The first Temple door did not open.");
        FinishDoorAnimations();
        var templeDoor = _layout.Objects.Single(obj => obj.Source.Key == _doors!.TempleDoor!.SourceKey);
        Walk(AdjacentTo(templeDoor));
        SelectObject(templeDoor);
        UseSelectedLockpick();
        AssertPrl04(UseDoor(templeDoor.Source.Key) == DoorUseStatus.Ready, "The lockpicked Temple door did not open.");
        FinishDoorAnimations();
        TakeTempleExit(1);

        var chest = _layout!.Objects.Single(obj => obj.Source.Offset == ExplosiveChestOffset);
        var explosive = world.Current.Items.Contents(chest.Source.Key).Single(item => item.Source.Header.Pid == 85);
        int retreat = AdjacentTo(chest);
        Walk(retreat);
        AssertPrl04(world.TakeItem(chest.Source.Key, explosive.Source.Key, 1, false) == ItemTakeStatus.Ready,
            "Could not collect the original Temple explosive.");
        var carried = world.CollectedItems.Single(item => item.Source.Key == explosive.Source.Key);
        var barrier = RehearsalBarrier() ?? throw new InvalidOperationException("Could not match the original Temple barrier.");
        int placement = BarrierPlacementApproach(carried) ?? throw new InvalidOperationException("No route to place the Temple explosive.");
        Walk(placement);
        var plan = ExplosiveUseProposal.Create(world, carried, 60, SkillRollOutcome.Success, false).Plan;
        AssertPrl04(world.CommitExplosiveUse(plan, false).Status == ExplosiveCommitStatus.Ready, "Could not place the original explosive.");
        AssertPrl04(FalloutGrid.Distance(retreat, placement) > ExplosiveUseProposal.SceneryRadius, "The retreat hex is within the blast radius.");
        Walk(retreat);
        AdvanceLiveExplosiveTime(600);
        AssertPrl04(world.Current.Scenery.Replaces(barrier.Key), "The original barrier did not open when the explosive detonated.");
        TakeTempleExit(2);

        var gate = _layout!.Objects.Single(obj => obj.Source.Key == _doors!.InitialTempleGateKey);
        Walk(AdjacentTo(gate));
        AssertPrl04(UseDoor(gate.Source.Key) == DoorUseStatus.Ready, "Cameron's original gate did not open.");
        FinishDoorAnimations();
        var cameron = _layout.Objects.Single(obj => obj.Source.Offset == CameronOffset);
        Walk(AdjacentTo(cameron));
        SelectObject(cameron);

        var oldRoll = _cameronRollOverride;
        _cameronRollOverride = () => 1;
        try
        {
            _checkingNavigation = false;
            OpenSpeechConsultation();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var dialogue = _speechWindow ?? throw new InvalidOperationException("Could not open Cameron's active dialogue.");
            foreach (int choice in new[] { 0, 0, 1, 0, 0 }) dialogue.PressLiveOption(choice);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            SetTemplePlayback(true);
            for (int i = 0; i < 240 && world.TempleProgress?.Departure.Phase != NpcDeparturePhase.Hidden; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                AdvanceTemplePlayback(0.25);
            }
        }
        finally
        {
            _checkingNavigation = true;
            _cameronRollOverride = oldRoll;
        }

        var arroyo = world.InspectTempleVillageRoute(false);
        if (arroyo is { Status: TempleWorldStatus.DoorRequired, DoorKey: { } door, TargetHex: { } approach })
        {
            Walk(approach);
            AssertPrl04(UseDoor(door) == DoorUseStatus.Ready, "The original exit door to Arroyo did not open.");
            FinishDoorAnimations();
            arroyo = world.InspectTempleVillageRoute(false);
        }
        AssertPrl04(arroyo.Status == TempleWorldStatus.Ready && arroyo.ExitHex.HasValue,
            $"The original exit to Arroyo is unavailable: {arroyo.Status}.");
        Walk(arroyo.ExitHex!.Value);
        UseExit();
        AssertPrl04(_campaign == world && world.CurrentMap == 4 && world.ArroyoReward?.Experience == 600,
            "The original arrival in Arroyo lost the campaign or its verified Speech reward.");

        Walk(ClosestExitTo(35));
        UseExit();
        AssertPrl04(world.CurrentMap == 35, "The original village exit did not reach the gardens.");
        Walk(ClosestExitTo(4));
        UseExit();
        AssertPrl04(world.CurrentMap == 4, "The original garden exit did not return to the village.");
        Walk(ClosestExitTo(5));
        UseExit();
        AssertPrl04(_campaign == world && world.CurrentMap == 5 && world.EnteredMaps.Contains(35),
            "The original village exit did not reach the bridge in the same session.");
        GD.Print("PRL05_PROLOGUE_ROUTE_OK: native Temple stairs, doors and explosive barrier, Cameron Speech, village reward, gardens round trip, bridge.");
    }
}
