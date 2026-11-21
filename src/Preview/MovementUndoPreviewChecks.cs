using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _movementUndoTest;

    private async Task CheckMovementUndo()
    {
        if (_campaign == null || _layout == null || _travel == null || _walkerNode == null)
            throw new InvalidDataException("Movement undo QA requires the original game data and player view.");

        var nav = _campaign.Current.Doors.Navigation(_elevation);
        var creature = _layout.Objects.Where(o => o.Source.Header.Elevation == _elevation
            && WorldSession.EncounterPids.Contains(o.Source.Header.Pid) && _bodies.ContainsKey(o.Source.Key))
            .MinBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _travel.Location.Hex))
            ?? throw new InvalidDataException("Movement undo QA requires an original Temple encounter.");
        var traps = _campaign.Traps.Select(row => row.Trap).Where(trap => trap.Elevation == _elevation).ToArray();
        bool OutsideTrapRadius(int hex) => traps.All(trap => FalloutGrid.Distance(trap.Tile, hex) > trap.Radius);
        int origin = Neighbors(creature.Source.Header.Tile).First(h => nav.Walkable(h) && !nav.IsExit(h) && OutsideTrapRadius(h));
        var start = _travel.Location with { Hex = origin, Rotation = 4 };
        _travel.Arrive(start);
        StartCombat(new CombatEncounter(start, new[] { creature.Source.Key }, "player"));
        CombatSession fight = _combat!;
        CombatantState player = fight.Get("player");
        Assert(fight.Active == player && player.Rotation == start.Rotation, "Combat did not begin with the player's map facing.");
        SetCameraFollow(false);
        _hud.SetInspectionVisible(false);
        _walkerNode.Position = CombatPoint(player, origin);
        _focus = _walkerNode.Position;
        UpdateCamera();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        void KeyPress(Key key, bool echo = false)
        {
            using var input = new InputEventKey { Pressed = true, PhysicalKeycode = key, Echo = echo };
            _UnhandledInput(input);
        }

        int Walk()
        {
            int destination = Neighbors(player.Hex).First(h => h != origin && OutsideTrapRadius(h)
                && fight.Preview(CombatActionProposal.Move(player.Id, h)).Status == CombatActionStatus.Ready
                && !_hud.MouseOverPanelAt(_camera.UnprojectPosition(CombatPoint(player, h)))
                && GroundHexAtScreen(_camera.UnprojectPosition(CombatPoint(player, h))) == h);
            using var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left,
                Position = _camera.UnprojectPosition(CombatPoint(player, destination)) };
            _UnhandledInput(click);
            Assert(player.Hex == destination, $"The combat click reached {player.Hex} instead of {destination}.");
            return destination;
        }

        int ap = player.ActionPoints;
        KeyPress(Key.M);
        Assert(_walkMode, "M did not enter the movement mode.");
        _forceCombatAnimation = true;
        int first = Walk();
        Assert(CombatAnimationBlocksInput, "Movement did not engage the animation gate.");
        var undoButton = (Button)_hud.Modular.FindChild("HudUndoMove", true, false);
        Assert(undoButton.Disabled, "The HUD offered undo while the walk was animating.");
        KeyPress(Key.Z);
        Assert(player.Hex == first && !fight.Log.OfType<CombatMoveUndone>().Any(), "Undo ran while the walk was animating.");
        ulong waitStarted = Time.GetTicksMsec();
        while (CombatAnimationBlocksInput && Time.GetTicksMsec() - waitStarted < 10000)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Assert(!CombatAnimationBlocksInput, "The movement animation gate did not clear.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Assert(!undoButton.Disabled, "The HUD did not enable undo when animation finished.");
        _forceCombatAnimation = false;
        int afterFirst = player.ActionPoints, firstRotation = player.Rotation;
        _ = Walk();
        Assert(player.ActionPoints < afterFirst && afterFirst < ap, "Both moves must spend AP.");
        int second = player.Hex;
        CombatHoverAtScreen(_camera.UnprojectPosition(CombatPoint(player, first)));
        Assert(_hud.CombatPreviewText.Contains("Z / Back"), "Movement hover did not expose undo.");
        KeyPress(Key.Z, echo: true);
        Assert(player.Hex == second, "A keyboard repeat ran undo.");
        KeyPress(Key.Z);
        Assert(player.Hex == first && player.ActionPoints == afterFirst && _travel.Location.Rotation == firstRotation,
            "Z did not undo exactly one move with its AP and heading.");

        KeyPress(Key.M);
        Assert(!_walkMode, "M did not return to observation mode.");
        Assert(undoButton.TooltipText.Contains("Back") && !undoButton.TooltipText.Contains('Z'),
            "The HUD advertised the attack mode key as undo in observation mode.");
        using (var back = new InputEventJoypadButton { Pressed = true, ButtonIndex = JoyButton.Back }) _UnhandledInput(back);
        Assert(player.Hex == origin && player.Rotation == start.Rotation && player.ActionPoints == ap && _travel.Location == start,
            "Back did not undo the previous move or restore the map pose.");
        Assert(_walkerNode.Position.IsEqualApprox(CombatPoint(player, origin))
            && (_playerRig == null || (_playerRig.Lag.IsZeroApprox()
                && Mathf.IsEqualApprox(_playerRig.Model.Rotation.Y, CreatureYaw(FalloutGrid.Facing(start.Rotation))))),
            "Undo did not restore the displayed position and facing.");
        Assert(_hud.Modular.LitActionPoints == Math.Min(ap, 10) && _hud.Modular.LogText.Contains("Movimento desfeito"),
            "Undo did not refresh the AP lights and monitor.");

        KeyPress(Key.M);
        int beforeHudUndo = Walk();
        var hud = _hud.Modular;
        var presentation = (hud.UserScale, hud.Expanded, hud.DebugBounds, hud.LogExpanded);
        try
        {
            hud.SetPresentation(.6f, false);
            hud.SetLogExpanded(true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var log = (Control)hud.FindChild("HudExpandedLogPanel", true, false);
            Assert(player.Hex == beforeHudUndo && log.IsVisibleInTree() && undoButton.IsVisibleInTree() && !undoButton.Disabled
                && !log.GetGlobalRect().Intersects(undoButton.GetGlobalRect()), "The expanded log overlapped the undo button.");
            Vector2 at = undoButton.GetGlobalRect().GetCenter();
            using var motion = new InputEventMouseMotion { Position = at, GlobalPosition = at };
            GetTree().Root.PushInput(motion, true);
            foreach (bool down in new[] { true, false })
            {
                using var click = new InputEventMouseButton { Pressed = down, ButtonIndex = MouseButton.Left,
                    ButtonMask = down ? MouseButtonMask.Left : 0, Position = at, GlobalPosition = at };
                GetTree().Root.PushInput(click, true);
            }
            Assert(player.Hex == origin && player.ActionPoints == ap, "The undo click did not reach the HUD with its log expanded.");
        }
        finally
        {
            hud.SetPresentation(presentation.UserScale, presentation.Expanded, presentation.DebugBounds);
            hud.SetLogExpanded(presentation.LogExpanded);
        }
        int final = Walk();
        ApplyCombatResult(fight.Execute(CombatActionProposal.OpenInventory(player.Id)));
        int lockedAp = player.ActionPoints;
        KeyPress(Key.Z);
        Assert(player.Hex == final && player.ActionPoints == lockedAp
            && _hud.NavigationStatusText == "Nenhum movimento pode ser desfeito neste turno."
            && fight.Log.OfType<CombatMoveUndone>().Count() == 3, "Undo was not refused after paying for inventory access.");
        GD.Print("MOVEMENT_UNDO_OK: original Temple encounter, click to walk, Z/Back and HUD with expanded log, exact pose/AP, animation gate and turn lock.");
    }

    private static System.Collections.Generic.IEnumerable<int> Neighbors(int hex) =>
        Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(hex, d)).OfType<int>();

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
