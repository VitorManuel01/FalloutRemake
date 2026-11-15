using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // Controlled QA of presentation timing on the original map. No MAP/PRO records or combat HP are edited.
    private async Task CheckAnimationGates()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? file = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, forced = _forceCombatAnimation,
            walking = _walkMode, inspection = _hud.InspectionVisible, posing = _posingActors;
        ulong? seed = _combatSeed;
        Vector3 focus = _focus; float yaw = _yaw, size = _camera.Size;
        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 3) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            _checkingNavigation = true; _combatEncounters = false; _forceCombatAnimation = false; _posingActors = false;
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet();
            StartWithCharacter(PlayerCharacter.Neutral); _hud.SetInspectionVisible(false);
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            var door = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset);
            var reachBefore = _navigation!.ReachableFrom(_walker!.CurrentHex);
            Assert(UseDoor(door.Source.Key) == DoorUseStatus.Ready && _kitDoors.ContainsKey(door.Source.Key), "Original first door has no opening animation.");
            var animation = _kitDoors[door.Source.Key].Player;
            animation.SpeedScale = 0;
            int beyond = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(door.Source.Header.Tile, d) ?? -1)
                .First(t => t >= 0 && _reachable!.Distance(t) >= 0 && reachBefore.Distance(t) < 0 && !_navigation.IsExit(t));
            Assert(RequestWalk(beyond).Status == RouteStatus.Ready && WalkWaitsForOpeningDoor(), "A route through an opening door did not retain the animation gate.");
            int beforeHex = _walker.CurrentHex; double beforeProgress = _walker.Progress; Vector3 beforePosition = _walkerNode!.Position;
            _checkingNavigation = false; AdvanceWalker(.5); _checkingNavigation = true;
            Assert(_walker.CurrentHex == beforeHex && _walker.Progress == beforeProgress && _walkerNode.Position == beforePosition
                && DoorStatus(door.Source.Key) == DoorUseStatus.Busy, "Navigation or reuse crossed an unfinished opening animation.");
            animation.SpeedScale = 1;
            animation.Advance(animation.GetAnimation(KitDoorClip).Length + .01);
            Assert(!IsDoorAnimating(door.Source.Key) && !WalkWaitsForOpeningDoor(), "Completed opening did not release traversal.");
            _checkingNavigation = false; AdvanceWalker(.02); _checkingNavigation = true;
            Assert(_walker.Progress > beforeProgress || _walker.CurrentHex != beforeHex, "Traversal remained blocked after the opening clip ended.");
            CompleteReadabilityWalk();
            Assert(_walker.CurrentHex == beyond, "The released route did not reach the other side of the real door.");
            GD.Print("DOOR_ANIMATION_GATE_OK: real kit door opens; crossing route and repeated use wait while clip plays, then original navigation reaches the far side after completion.");

            _focus = _walkerNode.Position; _camera.Size = 18; UpdateCamera(); await Frames();
            int target = Enumerable.Range(0, 40000).Where(t => _reachable!.Distance(t) is >= 4 and <= 8 && !_navigation.IsExit(t))
                .First(t =>
                {
                    Vector2 screen = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(t) - _layout.Origin, .01f));
                    var obj = InteractionObjectAtScreen(screen);
                    return !_hud.MouseOverPanelAt(screen) && GroundHexAtScreen(screen) == t
                        && obj?.Kind != PreviewKind.Door && (obj == null || !IsContainer(obj));
                });
            Vector2 destination = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(target) - _layout.Origin, .01f));
            using (var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, Position = destination }) _UnhandledInput(click);
            Assert(_walker.Moving && !PlayerRunning, "A single movement click did not start an ordinary walk.");
            Vector3 walkFrom = _walkerNode.Position;
            _checkingNavigation = false; AdvanceWalker(.02); _checkingNavigation = true; UpdateCreatureFacing(.02);
            float walkDistance = walkFrom.DistanceTo(_walkerNode.Position);
            using (var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, DoubleClick = true, Position = destination }) _UnhandledInput(click);
            Assert(PlayerRunning, "The second click on the same target did not request a run.");
            Vector3 runFrom = _walkerNode.Position;
            _checkingNavigation = false; AdvanceWalker(.02); _checkingNavigation = true; UpdateCreatureFacing(.02);
            float runDistance = runFrom.DistanceTo(_walkerNode.Position);
            Assert(runDistance > walkDistance * 1.5f && runDistance < walkDistance * 1.9f
                && _playerRig?.Player?.CurrentAnimation == "RunForward", "The run did not change actual movement speed and play the delivered RunForward clip.");
            if (_capture != null)
            {
                _posingActors = true; _playerRig!.Player!.Advance(.15); _playerRig.Player.Pause();
                await Capture(Path.ChangeExtension(_capture, "friendly-running.png"));
                _playerRig.Player.Play(); _posingActors = false;
            }
            CompleteReadabilityWalk();
            Assert(!PlayerRunning, "Running remained active after arriving.");
            GD.Print("DOUBLE_CLICK_RUNNING_OK: two real movement input events on one hex upgrade the active route; 1.7x measured displacement and authored RunForward clip; arrival clears running.");

            var creature = _layout.Objects.Where(o => o.Kind == PreviewKind.Critter && WorldSession.EncounterPids.Contains(o.Source.Header.Pid)
                    && Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(o.Source.Header.Tile, d) is int n && _reachable!.Distance(n) >= 0))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _campaign.Location.Hex)).ThenBy(o => o.Source.Offset).First();
            int approach = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(creature.Source.Header.Tile, d) ?? -1)
                .Where(t => t >= 0 && _reachable!.Distance(t) >= 0 && !_navigation.IsExit(t)).OrderBy(t => _reachable!.Distance(t)).First();
            RequestWalk(approach); CompleteReadabilityWalk();
            _combatSeed = 2026; StartCombat(new CombatEncounter(_campaign.Location, new[] { creature.Source.Key }, "player"));
            for (int turn = 0; turn < 8 && _combat?.Active is { IsPlayer: false }; turn++) RunEnemyTurn();
            Assert(_combat?.Active is { IsPlayer: true }, "Controlled encounter did not reach a player turn.");
            var fight = _combat!; var player = fight.Get("player"); var foe = fight.Get(creature.Source.Key);
            Assert(fight.Preview(CombatActionProposal.Attack("player", foe.Id)).Status == CombatActionStatus.Ready, "The real adjacent target cannot be attacked.");
            if (_walkMode) ToggleWalkMode();
            _focus = _bodies[foe.Id].GlobalPosition; _camera.Size = 7; UpdateCamera(); await Frames();
            Vector2 foeScreen = _camera.UnprojectPosition(_bodies[foe.Id].GlobalPosition);
            Assert(EnemyAtScreen(foeScreen)?.Id == foe.Id, "The attack click does not pick the real creature.");
            _forceCombatAnimation = true;
            int ap = player.ActionPoints, cost = player.Weapon.ActionPoints;
            CombatClickAtScreen(foeScreen);
            Assert(player.ActionPoints == ap - cost && CombatAnimationBlocksInput, "First attack did not commit exactly one blow and reserve its full animation.");
            var afterFirst = (player.ActionPoints, foe.HitPoints, fight.Turn.Round, fight.Turn.ActiveId, player.Hex);
            CombatClickAtScreen(foeScreen); OpenCalledShot(foe); EndCombatTurn();
            Assert(afterFirst == (player.ActionPoints, foe.HitPoints, fight.Turn.Round, fight.Turn.ActiveId, player.Hex) && _calledShot == null,
                "A repeated click, called shot or end-turn changed AP/damage/turn while the attack was pending.");
            await Frames(2);
            Assert(PlayerAttackAnimating, "The real player attack clip did not start.");
            if (_capture != null)
            {
                _posingActors = true; _playerRig!.Player!.Pause();
                await Capture(Path.ChangeExtension(_capture, "friendly-attack.png"));
                _playerRig.Player.Play(); _posingActors = false;
            }
            CombatClickAtScreen(foeScreen);
            Assert(afterFirst == (player.ActionPoints, foe.HitPoints, fight.Turn.Round, fight.Turn.ActiveId, player.Hex), "A second click restarted or resolved an attack during its clip.");
            ulong waitStarted = Time.GetTicksMsec();
            while (CombatAnimationBlocksInput && Time.GetTicksMsec() - waitStarted < 10000) await Frames(1);
            Assert(!CombatAnimationBlocksInput && foe.Alive && fight.Preview(CombatActionProposal.Attack("player", foe.Id)).Status == CombatActionStatus.Ready,
                "Attack completion did not release the next legal action.");
            int afterWait = player.ActionPoints;
            CombatClickAtScreen(foeScreen);
            Assert(player.ActionPoints == afterWait - cost, "A legal second attack was refused after the first animation finished.");
            GD.Print("PLAYER_ATTACK_ANIMATION_GATE_OK: live original encounter, immediate and mid-clip repeats/called-shot/end-turn preserve AP/HP/turn; the next attack commits after authored clip and queue finish.");
            MapLayoutWriter.Verify(_map!);
        }
        finally
        {
            foreach (var tween in _combatTweens.Values.Where(t => t.IsValid())) tween.Kill();
            CloseCalledShot(); DiscardCombat();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            _checkingNavigation = checking; _combatEncounters = encounters; _forceCombatAnimation = forced; _posingActors = posing; _combatSeed = seed;
            _hud.SetInspectionVisible(inspection); if (_walkMode != walking) ToggleWalkMode();
            _focus = focus; _yaw = yaw; _camera.Size = size; UpdateCamera();
            if (file != null) File.WriteAllBytes(CheckpointPath, file); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
