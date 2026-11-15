using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private async Task CheckFriendlyInteractions()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? checkpoint = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation;
        _checkingNavigation = true;
        void Assert(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
        async Task Physics() => await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        async Task FinishDoor(PreviewObject door)
        {
            ulong deadline = Time.GetTicksMsec() + 5000;
            while (IsDoorAnimating(door.Source.Key) && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(!IsDoorAnimating(door.Source.Key), "Friendly door animation never released interaction.");
        }
        Vector2 At(PreviewObject obj, float height)
        {
            _focus = Point(obj.Position, 0); _camera.Size = 24; UpdateCamera();
            return _camera.UnprojectPosition(Point(obj.Position, height));
        }
        void Hover(Vector2 screen)
        {
            ResetFriendlyInteraction(); UpdateFriendlyHover(screen, .49);
            Assert(!FriendlyHandReady, "Interaction hand appeared before 0.5 seconds.");
            UpdateFriendlyHover(screen, .02);
            Assert(FriendlyHandReady && _friendlyIcon?.Visible == true
                && _friendlyIcon.GetMeta("asset_id").AsString() == "vanilla:art/intrface/usegetn", "Dwell did not expose the original interaction icon.");
        }
        try
        {
            ResetWalker(); if (_walkMode) ToggleWalkMode();
            RequestWalk(24508); _walker!.Advance(.03); UpdateWalkerPosition();
            int stoppedAt = _walker.NextHex;
            var door = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset);
            Vector2 doorScreen = At(door, 1.2f); await Physics(); Hover(doorScreen);
            Assert(FriendlyHoveredObject?.Source.Key == door.Source.Key, "Friendly hover selected a different door.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "friendly-door-hover.png"));
            Hover(doorScreen);
            Assert(TryFriendlyClick(doorScreen) && _walker!.Moving && _friendlyPending?.Key == door.Source.Key
                && _doors!.Get(door.Source.Key)?.IsOpen == false, "Distant door click did not queue a real approach.");
            _walker!.Advance(1000); UpdateWalkerPosition(); RefreshReachability();
            Assert(_walker.CurrentHex == stoppedAt, "Interaction retargeting skipped the current step boundary.");
            CompleteFriendlyApproach();
            if (_walker.Moving) { _walker.Advance(1000); UpdateWalkerPosition(); RefreshReachability(); CompleteFriendlyApproach(); }
            Assert(_doors!.Get(door.Source.Key)?.IsOpen == true && _friendlyPending == null,
                "Door did not open through the existing action after reaching it.");
            await FinishDoor(door);
            Vector2 openDoorScreen = _camera.UnprojectPosition(_bodies[door.Source.Key].ToGlobal(new Vector3(-.4f, .5f, .25f)));
            await Physics(); Hover(openDoorScreen); TryFriendlyClick(openDoorScreen);
            Assert(_doors.Get(door.Source.Key)?.IsOpen == false, "Clicking the open door did not close it.");
            await FinishDoor(door);
            doorScreen = At(door, 1.2f); await Physics(); Hover(doorScreen); TryFriendlyClick(doorScreen);
            Assert(_doors.Get(door.Source.Key)?.IsOpen == true, "The closed door could not reopen through the hand interaction.");
            await FinishDoor(door);
            var pot = _layout.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            Vector2 potScreen = At(pot, .125f); await Physics(); Hover(potScreen);
            long count = _campaign!.CarriedCount;
            Assert(TryFriendlyClick(potScreen) && _walker.Moving && _loot == null, "Distant container skipped walking or opened before arrival.");
            _walker.Advance(1000); UpdateWalkerPosition(); RefreshReachability(); CompleteFriendlyApproach();
            Assert(_loot?.Visible == true && _lootOwner == pot.Source.Key && _campaign.CarriedCount == count,
                "Container click did not open the existing transfer window without taking items.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "friendly-container.png"));
            TakeAllFromContainer(); CloseLoot(); RefreshInteractionHighlights(true);
            Assert(!FriendlyContainsLoot(pot) && _interactionDull?.HighlightedIds.Contains(pot.Source.Key) == true
                && _interactionGold?.HighlightedIds.Contains(pot.Source.Key) != true, "An emptied container retained its gold outline instead of matte yellow.");
            ClearInteractionHighlights();
            RequestWalk(24508); _walker.Advance(1000); UpdateWalkerPosition(); RefreshReachability();
            potScreen = At(pot, .125f); await Physics(); Hover(potScreen); TryFriendlyClick(potScreen);
            Assert(_friendlyPending != null && _walker.Moving, "Cancellation fixture did not start an approach.");
            CancelFriendlyInteraction(); _walker.Advance(1000); UpdateWalkerPosition(); RefreshReachability(); CompleteFriendlyApproach();
            Assert(_loot == null && _friendlyPending == null, "Canceled approach reopened a transfer window.");
            var wall = _layout.Objects.First(o => o.Kind == PreviewKind.Wall);
            int looked = _friendlyLookTimes.Count; ObserveFriendlyObject(wall);
            foreach (var blocker in _layout.Objects.Where(o => EntityPresentation.IsBlockingProxy(o.Source))) ObserveFriendlyObject(blocker);
            Assert(_friendlyLookTimes.Count == looked, "Structural wall observation entered the player log.");
            var creature = _layout.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Critter && !FriendlyHasSpeech(o)
                && !FriendlyIsCorpse(o));
            Assert(creature == null || !FriendlyCanInteract(creature), "A living hostile creature offered the loot hand.");
            // Controlled checkpoint fixture, not a claim that this test played Cameron's fight. The domain validates
            // its source key, exact PRO XP, locked duel gate and killed outcome just as a real saved fight.
            var original = _campaign.Current.Map;
            var actorSource = original.ObjectLayers.SelectMany(l => l.Objects).Single(o => o.Offset == CameronOffset);
            var nav = _campaign.Current.Doors.Navigation(2);
            int side = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(actorSource.Header.Tile, d))
                .Where(t => t.HasValue && nav.Walkable(t.Value) && !nav.IsExit(t.Value)).Select(t => t!.Value).First();
            var beforeCorpse = _campaign.Capture(_mapCatalog.Source.Sha256);
            var aliveFixture = beforeCorpse with { CurrentMap = 3,
                Areas = beforeCorpse.Areas.Select(a => a.Map == 3 ? a with { Location = new(3, 2, side, 0) } : a).ToArray() };
            CheckpointFile.Write(CheckpointPath, aliveFixture); LoadCheckpoint();
            var actor = _layout!.Objects.Single(o => o.Source.Key == actorSource.Key);
            Assert(_campaign.Current.Items.IsBody(actor.Source.Key) && !FriendlyIsCorpse(actor)
                && FriendlyHasSpeech(actor) && !FriendlyContainsLoot(actor), "A living NPC's inventory was mistaken for corpse loot.");
            ObserveFriendlyObject(actor);
            Assert(!_friendlyLookTimes.ContainsKey(actor.Source.Key + ":body"), "A living NPC was observed as remains.");
            var profile = TempleNpcDepartureProfile.Create(original, new GameData(_directory!).Read);
            var gate = profile.LockedGate();
            int experience = CritterPrototypeData.Read(original.Prototypes.Single(p => p.Pid == actorSource.Header.Pid)).Experience;
            var corpseFixture = aliveFixture with {
                Duel = new SavedTempleDuel(TempleDuelOutcome.Killed, Array.Empty<CustodyItem>()),
                Combat = aliveFixture.Combat! with { Defeated = new[] { new DefeatedCritter(3, actorSource.Key, actorSource.Header.Pid, 2, actorSource.Header.Tile) }, Experience = experience },
                Areas = aliveFixture.Areas.Select(a => a.Map == 3 ? a with { Session = a.Session with {
                    Doors = a.Session.Doors.Select(d => d.Key == gate.Source.Key ? new SavedDoor(d.Key, gate.Flags, gate.OpenFlags) : d).ToArray() } } : a).ToArray() };
            CheckpointFile.Write(CheckpointPath, corpseFixture); LoadCheckpoint();
            actor = _layout!.Objects.Single(o => o.Source.Key == actorSource.Key);
            Assert(FriendlyIsCorpse(actor) && !FriendlyHasSpeech(actor) && FriendlyContainsLoot(actor), "Validated corpse fixture did not expose its original loot.");
            Vector2 corpseScreen = At(actor, .3f); await Physics(); Hover(corpseScreen);
            RefreshInteractionHighlights(true);
            Assert(_interactionRed?.HighlightedIds.Contains(actor.Source.Key) == true, "Alt did not show a red silhouette for a corpse with items.");
            if (_capture != null)
            {
                using var heldAlt = new InputEventKey { PhysicalKeycode = Key.Alt, Keycode = Key.Alt, Pressed = true };
                Input.ParseInputEvent(heldAlt);
                await Capture(Path.ChangeExtension(_capture, "friendly-corpse-loot.png"));
                using var releasedAlt = new InputEventKey { PhysicalKeycode = Key.Alt, Keycode = Key.Alt, Pressed = false };
                Input.ParseInputEvent(releasedAlt);
            }
            Hover(corpseScreen); TryFriendlyClick(corpseScreen);
            Assert(_loot?.Visible == true && _lootOwner == actor.Source.Key, "Clicking a nearby lootable corpse did not open the normal transfer window.");
            TakeAllFromContainer(); CloseLoot(); RefreshInteractionHighlights(true);
            Assert(!FriendlyContainsLoot(actor) && !FriendlyCanInteract(actor)
                && _interactionRed?.HighlightedIds.Contains(actor.Source.Key) != true, "An emptied corpse retained the loot hand or gold/red loot highlight.");
            MapLayoutWriter.Verify(_map!);
            GD.Print("FRIENDLY_INTERACTION_OK: 0.5-second original use icon, observe wall filter, real door/container approach and automatic existing action, no remote transfer, cancellation and live-creature refusal.");
            GD.Print("FRIENDLY_CORPSE_FIXTURE_OK: domain-validated checkpoint fixture; living inventory is not corpse loot, dead Cameron's original key gives hand/red Alt, taking it removes both.");
        }
        finally
        {
            CloseLoot(); ResetFriendlyInteraction(); ClearInteractionHighlights(); _checkingNavigation = checking;
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (checkpoint != null) File.WriteAllBytes(CheckpointPath, checkpoint); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
