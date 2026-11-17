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
    private async Task CheckSkilldexLockpick()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? file = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode, inspection = _hud.InspectionVisible;
        Vector3 focus = _focus; float yaw = _yaw, size = _camera.Size;
        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        void FinishDoorClip(string key)
        {
            if (_kitDoors.TryGetValue(key, out var kit) && kit.Player.IsPlaying())
                kit.Player.Advance(kit.Player.CurrentAnimationLength + .05);
            RefreshDoorAnimationGates();
        }
        int CountOccurrences(string haystack, string needle)
        {
            int count = 0, index = 0;
            while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0) { count++; index += needle.Length; }
            return count;
        }
        Vector2 FrameObject(PreviewObject obj)
        {
            Vector3 world = _bodies[obj.Source.Key].GlobalPosition;
            SetCameraFollow(false);
            _focus = new Vector3(world.X, 0, world.Z);
            _camera.Size = 18;
            UpdateCamera();
            return _camera.UnprojectPosition(world);
        }
        void LeftClick(Vector2 screen)
        {
            using var press = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, Position = screen };
            _UnhandledInput(press);
            using var release = new InputEventMouseButton { Pressed = false, ButtonIndex = MouseButton.Left, Position = screen };
            _UnhandledInput(release);
        }
        void RightClick(Vector2 screen)
        {
            using var press = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right, Position = screen };
            _UnhandledInput(press);
            using var release = new InputEventMouseButton { Pressed = false, ButtonIndex = MouseButton.Right, Position = screen };
            _UnhandledInput(release);
        }
        async Task<BaseButton> OpenSkilldexAndLockpick()
        {
            OpenHudSkilldex();
            await Frames();
            Assert(InspectorOpen && _modularWindow != null, "Skilldex did not open.");
            var button = _hud.FindChild("HudLockpick", true, false) as BaseButton
                ?? throw new InvalidDataException("HudLockpick button missing from Skilldex.");
            Assert(!button.Disabled, "HudLockpick should be enabled for Skilldex targeting even with no door selected.");
            button.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(!InspectorOpen && _pendingSkillUse == CharacterSkill.Lockpick, "Clicking HudLockpick did not close Skilldex and enter Lockpick targeting.");
            RefreshWorldCursor();
            Assert(_classicCursor.WorldSkillTarget && !_classicCursor.WorldHidden && !_classicCursor.WorldInteract,
                "Skilldex Lockpick targeting did not activate crossuse cursor state.");
            return button;
        }

        try
        {
            _checkingNavigation = true;
            _combatEncounters = false;
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            StartWithCharacter(PlayerCharacter.Neutral);
            _hud.SetInspectionVisible(false);
            if (_walkMode) ToggleWalkMode();

            // Open the first door cleanly so the hallway leading to the Elevation 1 locked door is reachable.
            var firstDoor = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset);
            var lockedDoor = _layout.Objects.Single(o => o.Source.Offset == LockedDoorOffset);
            var pot = _layout.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            Assert(UseDoor(firstDoor.Source.Key) == DoorUseStatus.Ready, "Failed to open Temple Room 1 door.");
            FinishDoorClip(firstDoor.Source.Key);
            RefreshReachability();

            int hallwayHex = Enumerable.Range(0, 40000)
                .First(t => _reachable!.Distance(t) >= 0 && !_navigation!.IsExit(t)
                    && FalloutGrid.Distance(t, lockedDoor.Source.Header.Tile) is >= 3 and <= 5);
            Assert(RequestWalk(hallwayHex).Status == RouteStatus.Ready, "Could not walk to hallway before locked door.");
            CompleteReadabilityWalk();
            if (_walkMode) ToggleWalkMode();

            Vector2 doorScreen = FrameObject(lockedDoor);
            await Frames();
            doorScreen = _camera.UnprojectPosition(_bodies[lockedDoor.Source.Key].GlobalPosition);
            Assert(!_hud.MouseOverPanelAt(doorScreen) && InteractionObjectAtScreen(doorScreen)?.Source.Key == lockedDoor.Source.Key,
                "Framed locked door is not pickable on screen.");

            // 1. Clicking locked door BEFORE Skilldex refuses opening and logs "A porta está trancada." repeatedly.
            ClearSelection();
            _skills.Reset();
            int logsBefore = CountOccurrences(_hud.Modular.LogText, "A porta está trancada.");
            UpdateFriendlyHover(doorScreen, FriendlyHoverDelay + 0.05); RefreshWorldCursor();
            Assert(FriendlyHandReady && FriendlyInteractionHint.Contains("trancada") && !FriendlyInteractionHint.Contains("arrombar"),
                $"Locked door pre-Skilldex hover hint incorrect: '{FriendlyInteractionHint}'.");
            LeftClick(doorScreen);
            if (_walker!.Moving) { CompleteReadabilityWalk(); CompleteFriendlyApproach(); }
            Assert(_doors!.Get(lockedDoor.Source.Key)!.IsLocked && !_doors.Get(lockedDoor.Source.Key)!.IsOpen,
                "Pre-Skilldex click unlocked or opened the locked door.");
            Assert(_skills.LastCheck == null, "Pre-Skilldex click illegally rolled Lockpick.");
            Assert(CountOccurrences(_hud.Modular.LogText, "A porta está trancada.") >= logsBefore + 1,
                "Pre-Skilldex click did not log 'A porta está trancada.' in the HUD log.");

            UpdateFriendlyHover(doorScreen, FriendlyHoverDelay + 0.05);
            LeftClick(doorScreen);
            if (_walker.Moving) { CompleteReadabilityWalk(); CompleteFriendlyApproach(); }
            Assert(CountOccurrences(_hud.Modular.LogText, "A porta está trancada.") >= logsBefore + 2,
                "Repeated pre-Skilldex clicks did not repeat 'A porta está trancada.' in the HUD log.");

            // 2. Right-click and Esc cancel Skilldex Lockpick targeting without rolling.
            ClearSelection();
            await OpenSkilldexAndLockpick();
            RightClick(doorScreen);
            Assert(_pendingSkillUse == null && !_classicCursor.WorldSkillTarget && _skills.LastCheck == null,
                "Right-click did not cancel Skilldex Lockpick targeting.");

            await OpenSkilldexAndLockpick();
            using (var esc = new InputEventKey { Pressed = true, PhysicalKeycode = Key.Escape }) _UnhandledInput(esc);
            Assert(_pendingSkillUse == null && !_classicCursor.WorldSkillTarget && _skills.LastCheck == null,
                "Escape did not cancel Skilldex Lockpick targeting.");

            // 3. Empty floor keeps targeting active; non-door object refuses cleanly; unlocked non-lockpickable door refuses cleanly.
            _focus = Point(FalloutGrid.HexCenter(hallwayHex) - _layout.Origin, 0);
            _camera.Size = 18;
            UpdateCamera();
            await Frames();
            Rect2 safe = _hud.CameraSafeRect;
            int emptyHex = Enumerable.Range(0, 40000).First(t =>
            {
                if (_reachable!.Distance(t) < 0 || _navigation!.IsExit(t)) return false;
                Vector2 s = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(t) - _layout.Origin, .01f));
                return safe.HasPoint(s) && !_hud.MouseOverPanelAt(s)
                    && InteractionObjectAtScreen(s) == null && FriendlyGroundAtScreen(s) == null;
            });
            Vector2 emptyScreen = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(emptyHex) - _layout.Origin, .01f));
            await OpenSkilldexAndLockpick();
            LeftClick(emptyScreen);
            Assert(_pendingSkillUse == CharacterSkill.Lockpick && _classicCursor.WorldSkillTarget,
                "Clicking empty floor dropped Skilldex Lockpick targeting.");

            Vector2 potScreen = FrameObject(pot);
            await Frames();
            potScreen = _camera.UnprojectPosition(_bodies[pot.Source.Key].GlobalPosition);
            LeftClick(potScreen);
            Assert(_pendingSkillUse == null && !_classicCursor.WorldSkillTarget && _skills.LastCheck == null
                && _hud.Modular.LogText.Contains("não possui fechadura"),
                "Clicking a non-door object did not refuse Skilldex Lockpick cleanly.");

            // 4. Skilldex -> Arrombar from afar walks up to Elevation 1 locked door, unlocks it, keeps it closed, grants +25 XP.
            if (_walker.CurrentHex != hallwayHex)
            {
                if (!_walkMode) ToggleWalkMode();
                Assert(RequestWalk(hallwayHex).Status == RouteStatus.Ready, "Could not return to hallway hex.");
                CompleteReadabilityWalk();
            }
            if (_walkMode) ToggleWalkMode();
            Assert(LockpickStatus(lockedDoor.Source.Key) == DoorUseStatus.TooFar,
                "Expected hallway hex to require walking to LockedDoorOffset.");

            doorScreen = FrameObject(lockedDoor);
            await Frames();
            doorScreen = _camera.UnprojectPosition(_bodies[lockedDoor.Source.Key].GlobalPosition);
            ClearSelection();
            int xpBefore = _campaign!.Experience;
            await OpenSkilldexAndLockpick();
            UpdateFriendlyHover(doorScreen, 0.01);
            Assert(FriendlyInteractionHint == "Arrombar porta trancada",
                $"Skilldex hover hint mismatch without dwell: '{FriendlyInteractionHint}'.");
            LeftClick(doorScreen);
            Assert(_pendingSkillUse == null && !_classicCursor.WorldSkillTarget,
                "Clicking target door did not consume Skilldex Lockpick targeting.");
            CompleteReadabilityWalk();
            CompleteFriendlyApproach();
            Assert(!_doors.Get(lockedDoor.Source.Key)!.IsLocked && !_doors.Get(lockedDoor.Source.Key)!.IsOpen,
                "Skilldex Lockpick click did not walk up and unlock (while leaving closed) the Elevation 1 door.");
            Assert(_skills.LastCheck != null && _campaign.Experience == xpBefore + 25,
                $"Skilldex Lockpick XP mismatch: before={xpBefore}, after={_campaign.Experience}.");
            Assert(_hud.Modular.LogText.Contains("Porta destrancada.") && _hud.Modular.LogText.Contains("+25 XP"),
                "HUD log missing unlock and +25 XP confirmation.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "skilldex-lockpick.png"));

            // 5. Normal hand click now opens the unlocked Elevation 1 door cleanly.
            doorScreen = FrameObject(lockedDoor);
            await Frames();
            doorScreen = _camera.UnprojectPosition(_bodies[lockedDoor.Source.Key].GlobalPosition);
            UpdateFriendlyHover(doorScreen, FriendlyHoverDelay + 0.05);
            Assert(FriendlyInteractionHint == "Abrir porta", $"Expected 'Abrir porta' after unlock, got '{FriendlyInteractionHint}'.");
            LeftClick(doorScreen);
            FinishDoorClip(lockedDoor.Source.Key);
            Assert(_doors.Get(lockedDoor.Source.Key)!.IsOpen, "Normal click on unlocked Elevation 1 door did not open it.");

            GD.Print("SKILLDEX_LOCKPICK_OK: pre-Skilldex click refused and logged; Skilldex Arrombar enabled without selection, activated crossuse cursor, Right/Esc cancel, empty floor hold, non-door refusal, remote walk-to-door unlock +25 XP, and post-unlock door opening verified.");
        }
        finally
        {
            CancelSkilldexTargeting();
            CancelFriendlyInteraction();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            _checkingNavigation = checking; _combatEncounters = encounters;
            _hud.SetInspectionVisible(inspection);
            if (_walkMode != walking) ToggleWalkMode();
            _focus = focus; _yaw = yaw; _camera.Size = size; UpdateCamera();
            ClearInteractionHighlights(); ResetFriendlyInteraction(); RefreshWorldCursor();
            if (file != null) File.WriteAllBytes(CheckpointPath, file); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
