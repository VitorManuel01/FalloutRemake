using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _friendlyInteractionTest;
    private async Task CheckFriendlyWorld()
    {
        bool checking = _checkingNavigation;
        _checkingNavigation = true;
        void Assert(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
        async Task Frames() { for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            CheckWorldVisualCleanup();
            if (_walkMode) ToggleWalkMode();
            using var right = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right };
            _UnhandledInput(right); RefreshWorldCursor();
            Assert(_walkMode && _classicCursor.WorldHidden, "Right mouse did not enter movement mode with its pointer hidden.");
            _UnhandledInput(right); RefreshWorldCursor();
            Assert(!_walkMode && !_classicCursor.WorldHidden, "Right mouse did not exit movement mode and restore observation pointer.");
            _UnhandledInput(right); RefreshWorldCursor();
            Assert(_walkMode && _classicCursor.WorldHidden, "A subsequent right click did not toggle movement back on.");
            _UnhandledInput(right); RefreshWorldCursor();
            Assert(!_walkMode && !_classicCursor.WorldHidden, "Right mouse did not toggle back out of movement mode.");
            using var mode = new InputEventKey { PhysicalKeycode = Key.M, Pressed = true };
            _UnhandledInput(mode); RefreshWorldCursor();
            Assert(_walkMode && _classicCursor.WorldHidden, "M did not enter movement mode with its pointer hidden.");
            _UnhandledInput(mode); RefreshWorldCursor();
            Assert(!_walkMode && !_classicCursor.WorldHidden, "M failed to toggle both ways.");
            var door = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset);
            SelectObject(door); Assert(_highlight?.Visible == false && _arrow?.Visible == false, "Selection painted yellow helpers.");
            byte[] before = CheckpointFile.Encode(_campaign!.Capture(_mapCatalog!.Source.Sha256));
            using var alt = new InputEventKey { PhysicalKeycode = Key.Alt, Keycode = Key.Alt, Pressed = true };
            Input.ParseInputEvent(alt); await Frames(); RefreshInteractionHighlights();
            Assert(_interactablesHighlighted && _interactionObjectives!.HighlightedIds.Contains(door.Source.Key)
                && !_interactionGold!.HighlightedIds.Contains(door.Source.Key) && !_interactionDull!.HighlightedIds.Contains(door.Source.Key),
                "Holding Alt failed to outline the real door as an exploration objective.");
            var pot = _layout.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            Assert(_interactionGold!.HighlightedIds.Contains(pot.Source.Key), "A container with items lacks its gold outline.");
            _focus = (Point(door.Position, 0) + Point(pot.Position, 0)) / 2; _camera.Size = 20; UpdateCamera();
            RefreshInteractionHighlights();
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "friendly-alt.png"));
            using var releaseAlt = new InputEventKey { PhysicalKeycode = Key.Alt, Keycode = Key.Alt, Pressed = false };
            Input.ParseInputEvent(releaseAlt); await Frames(); RefreshInteractionHighlights();
            Assert(!_interactablesHighlighted && _interactionDull!.HighlightedIds.Count == 0 && _interactionGold!.HighlightedIds.Count == 0
                && _interactionObjectives!.HighlightedIds.Count == 0,
                "Releasing Alt retained outlines.");
            Assert(before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))), "Highlighting changed gameplay state.");
            _focus = _walkerNode!.Position; _camera.Size = 18; UpdateCamera();
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "friendly-world.png"));
            GD.Print("FRIENDLY_POINTER_ALT_OK: right mouse and M toggle movement/observation both ways, movement pointer hidden, selection helpers absent, physical Alt key highlights real door and full container then clears without changing world.");
            await CheckFriendlyInteractions();
            await CheckSkilldexLockpick();
            await CheckAnimationGates();
            await CheckCalledShot();
            GD.Print("FRIENDLY_WORLD_TEST_OK");
        }
        finally
        {
            using var release = new InputEventKey { PhysicalKeycode = Key.Alt, Keycode = Key.Alt, Pressed = false };
            Input.ParseInputEvent(release); ClearInteractionHighlights(); ResetFriendlyInteraction();
            _checkingNavigation = checking; RefreshWorldCursor();
        }
    }
}
