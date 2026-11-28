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
    /// <summary>
    /// The player's aimed attack: past the first door the player opens a fight on the nearest creature and closes in. On a
    /// turn beside it, Ctrl+click on the creature opens the called-shot window with the eight CE locations, each with the
    /// fight's own odds and the extra AP; cancelling spends nothing; choosing the eyes strikes them for the blow's AP + 1.
    /// </summary>
    private async Task CheckCalledShot()
    {
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode; _checkingNavigation = true; _combatEncounters = false;
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        byte[]? checkpointBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        try
        {
            ResetWalker(); if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk(); UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            PreviewObject creature = _layout.Objects.Where(o => WorldSession.EncounterPids.Contains(o.Source.Header.Pid) && o.Source.Header.Elevation == _campaign!.Location.Elevation
                    && Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(o.Source.Header.Tile, d) is int n && _reachable!.Distance(n) >= 0))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _campaign!.Location.Hex)).ThenBy(o => o.Source.Offset).First();
            string key = creature.Source.Key;
            _combatSeed = 2026;
            StartCombat(new CombatEncounter(_campaign!.Location, new[] { key }, "player"));
            CombatantState player = _combat!.Get("player"), foe = _combat.Get(key);
            CombatActionProposal Eyes() => CombatActionProposal.Attack("player", key, HitLocation.Eyes);

            // Close in until a turn starts beside the creature with the AP for an aimed blow.
            for (int guard = 0; guard < 200; guard++)
            {
                if (_combat == null) throw new InvalidDataException("The fight ended before an aimed blow.");
                if (_combat.Active is { IsPlayer: false }) { UpdateCombat(EnemyTurnDelay); continue; }
                if (_combat.Preview(Eyes()).Status == CombatActionStatus.Ready) break;
                CombatActionPreview plain = _combat.Preview(CombatActionProposal.Attack("player", key));
                if (plain.Status == CombatActionStatus.OutOfRange && player.StepsAffordable(1) > 0
                    && _combat.Movement.Path(player, h => FalloutGrid.Distance(h, foe.Hex) <= player.Weapon.Range) is { Length: > 0 } path)
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move("player", path[player.StepsAffordable(path.Length) - 1])));
                else ApplyCombatResult(_combat.Execute(CombatActionProposal.EndTurn("player")));
            }
            if (_combat?.Active != player || _combat.Preview(Eyes()).Status != CombatActionStatus.Ready) throw new InvalidDataException("No turn beside the creature with AP to aim.");
            int cost = player.Weapon.ActionPoints + 1, before = player.ActionPoints;

            void AimedClick()
            {
                // Centre the view on the creature, as a player would, so the click lands outside the HUD panels.
                Vector3 body = _bodies[key].GlobalPosition;
                SetCameraFollow(false); _focus = new Vector3(body.X, 0, body.Z); UpdateCamera();
                Vector2 screen = _camera.UnprojectPosition(body);
                using (var press = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, CtrlPressed = true, Position = screen }) _UnhandledInput(press);
                using (var release = new InputEventMouseButton { Pressed = false, ButtonIndex = MouseButton.Left, CtrlPressed = true, Position = screen }) _UnhandledInput(release);
                if (_calledShot == null) throw new InvalidDataException($"Ctrl+click on the creature did not open the called-shot window (screen {screen}, panel {_hud.MouseOverPanelAt(screen)}, "
                    + $"found {EnemyAtScreen(screen)?.Id ?? "none"}, active {_combat?.Active?.Id}, inspector {InspectorOpen}).");
            }
            AimedClick();
            foreach (HitLocation location in VatsAnatomy.Locations)
            {
                CombatActionPreview odds = _combat.Preview(CombatActionProposal.Attack("player", key, location));
                string text = _calledShot!.ButtonFor(location).Text;
                if (!text.StartsWith(_calledShot.LocationLabel(location)) || !text.Contains($"{odds.ToHit!.Chance}%") || !text.Contains($"{cost} AP"))
                    throw new InvalidDataException($"The {location} option differs from the rules: {text}.");
            }
            int torso = _combat.Preview(CombatActionProposal.Attack("player", key, HitLocation.Torso)).ToHit!.Chance, eyes = _combat.Preview(Eyes()).ToHit!.Chance;
            if (eyes >= torso && torso > CombatResolver.MinimumChance) throw new InvalidDataException("The eyes are not harder to hit than the torso.");
            // VATS 3D: the view switched to its own perspective camera; cancelling puts the isometric one back.
            if (GetViewport().GetCamera3D() == _camera || GetViewport().GetCamera3D()?.Projection != Camera3D.ProjectionType.Perspective)
                throw new InvalidDataException("VATS did not switch to its perspective camera.");
            _calledShot!.Cancel();
            if (_calledShot != null || player.ActionPoints != before) throw new InvalidDataException("Cancelling the window spent AP or left it open.");
            if (GetViewport().GetCamera3D() != _camera) throw new InvalidDataException("Leaving VATS did not restore the isometric camera.");

            AimedClick();
            if (_capture != null)
            {
                await Frames(30); // the camera dolly-in and the flash settle
                _calledShot!.ButtonFor(HitLocation.Head).GrabFocus();
                await Frames(2);
                await Capture(Path.ChangeExtension(_capture, "called-shot.png"));
            }
            // VATS 3D: a click queues the shot; executing the queue runs it.
            _calledShot!.ButtonFor(HitLocation.Eyes).EmitSignal(Button.SignalName.Pressed);
            if (_calledShot!.QueuedCount != 1 || player.ActionPoints != before) throw new InvalidDataException("Queuing the eyes rolled or spent AP before executing.");
            _calledShot!.ExecuteButton.EmitSignal(Button.SignalName.Pressed);
            AttackResolved attack = _combat!.Log.OfType<AttackResolved>().Last(a => a.AttackerId == "player");
            if (_calledShot != null || attack.Location != HitLocation.Eyes || attack.ActionPointsSpent != cost || attack.Chance != eyes
                || !_hud.CombatLogText.Contains("mirando os olhos"))
                throw new InvalidDataException("Choosing the eyes did not strike them for the aimed cost: " + _hud.CombatLogText);
            GD.Print($"CALLED_SHOT_OK: Ctrl+click on {key} opened the eight CE locations with the fight's odds (torso {torso}%, eyes {eyes}%) at {cost} AP; cancelling spent nothing; the eyes were struck for {cost} AP ({(attack.Hit ? "hit" : "miss")}, roll {attack.Roll}).");
        }
        finally
        {
            _combatSeed = null; DiscardCombat(); _combatEncounters = encounters; _checkingNavigation = checking;
            if (checkpointBefore != null) File.WriteAllBytes(CheckpointPath, checkpointBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            ResetWalker(); if (_walkMode != walking) ToggleWalkMode();
        }
    }

    /// <summary>
    /// VATS 3D, fatia 2: in a fight with two creatures VATS opens on the far one, ←/→ moves to the near one without
    /// leaving VATS or spending AP (same camera, labels now the near one's odds, the aimed part kept), and choosing its
    /// eyes strikes that creature, not the one VATS opened on.
    /// </summary>
    private async Task CheckVatsTargets()
    {
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode; _checkingNavigation = true; _combatEncounters = false;
        byte[]? checkpointBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            ResetWalker(); if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk(); UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            PreviewObject[] creatures = _layout.Objects.Where(o => WorldSession.EncounterPids.Contains(o.Source.Header.Pid) && o.Source.Header.Elevation == _campaign!.Location.Elevation
                    && Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(o.Source.Header.Tile, d) is int n && _reachable!.Distance(n) >= 0))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _campaign!.Location.Hex)).ThenBy(o => o.Source.Offset).Take(2).ToArray();
            if (creatures.Length < 2) throw new InvalidDataException("VATS targets: the Temple has no two creatures on the player's elevation.");
            string near = creatures[0].Source.Key, far = creatures[1].Source.Key;
            _combatSeed = 2027;
            StartCombat(new CombatEncounter(_campaign!.Location, new[] { near, far }, "player"));
            CombatantState player = _combat!.Get("player"), nearFoe = _combat.Get(near);
            CombatActionProposal Eyes(string id) => CombatActionProposal.Attack("player", id, HitLocation.Eyes);
            for (int guard = 0; guard < 200; guard++)
            {
                if (_combat == null) throw new InvalidDataException("VATS targets: the fight ended before an aimed blow.");
                if (_combat.Active is { IsPlayer: false }) { UpdateCombat(EnemyTurnDelay); continue; }
                if (_combat.Preview(Eyes(near)).Status == CombatActionStatus.Ready) break;
                CombatActionPreview plain = _combat.Preview(CombatActionProposal.Attack("player", near));
                if (plain.Status == CombatActionStatus.OutOfRange && player.StepsAffordable(1) > 0
                    && _combat.Movement.Path(player, h => FalloutGrid.Distance(h, nearFoe.Hex) <= player.Weapon.Range) is { Length: > 0 } path)
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move("player", path[player.StepsAffordable(path.Length) - 1])));
                else ApplyCombatResult(_combat.Execute(CombatActionProposal.EndTurn("player")));
            }
            if (_combat?.Active != player || _combat.Preview(Eyes(near)).Status != CombatActionStatus.Ready) throw new InvalidDataException("VATS targets: no turn beside the near creature.");
            if (!_combat.Get(far).Alive) throw new InvalidDataException("VATS targets: the far creature died before the check.");
            int before = player.ActionPoints;

            OpenCalledShot(_combat.Get(far));
            await Frames(2);
            VatsView view = _calledShot ?? throw new InvalidDataException("VATS targets: VATS did not open.");
            if (_vatsFoeId != far || !view.TargetText.Contains("/2")) throw new InvalidDataException($"VATS targets: opened on {_vatsFoeId}, header '{view.TargetText}'.");
            Camera3D? camera = GetViewport().GetCamera3D();
            view.ButtonFor(HitLocation.Eyes).EmitSignal(Control.SignalName.FocusEntered);
            // ← / → (or the arrows) step through the fight's targets; the near creature is the other one.
            int steps = 0;
            while (_vatsFoeId != near && steps++ < 2) view.NextTargetButton.EmitSignal(Button.SignalName.Pressed);
            await Frames(2);
            if (_vatsFoeId != near || _calledShot != view || GetViewport().GetCamera3D() != camera || player.ActionPoints != before)
                throw new InvalidDataException($"VATS targets: switching left VATS, changed camera or spent AP (foe {_vatsFoeId}, AP {player.ActionPoints}/{before}).");
            if (view.HighlightedLocation != HitLocation.Eyes) throw new InvalidDataException($"VATS targets: the aimed part was not kept ({view.HighlightedLocation}).");
            foreach (HitLocation location in VatsAnatomy.Locations)
            {
                CombatActionPreview odds = _combat.Preview(CombatActionProposal.Attack("player", near, location));
                string text = view.ButtonFor(location).Text;
                if (odds.ToHit is { } hit && !text.Contains($"{hit.Chance}%")) throw new InvalidDataException($"VATS targets: {location} shows '{text}', the rules {hit.Chance}%.");
            }
            int eyes = _combat.Preview(Eyes(near)).ToHit!.Chance;
            if (_capture != null) { await Frames(20); await Capture(Path.ChangeExtension(_capture, "vats-switch.png")); }
            view.ButtonFor(HitLocation.Eyes).EmitSignal(Button.SignalName.Pressed);
            view.ExecuteButton.EmitSignal(Button.SignalName.Pressed);
            AttackResolved attack = _combat!.Log.OfType<AttackResolved>().Last(a => a.AttackerId == "player");
            if (_calledShot != null || attack.TargetId != near || attack.Location != HitLocation.Eyes || attack.Chance != eyes || GetViewport().GetCamera3D() != _camera)
                throw new InvalidDataException($"VATS targets: the switched target was not the one struck ({attack.TargetId}, {attack.Location}, {attack.Chance}%).");
            GD.Print($"VATS_TARGETS_OK: VATS opened on {far}, stepped to {near} in {steps} step(s) without spending AP or leaving VATS, kept the eyes, and struck {near}'s eyes at {eyes}% ({(attack.Hit ? "hit" : "miss")}).");
        }
        finally
        {
            _combatSeed = null; DiscardCombat(); _combatEncounters = encounters; _checkingNavigation = checking;
            if (checkpointBefore != null) File.WriteAllBytes(CheckpointPath, checkpointBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            ResetWalker(); if (_walkMode != walking) ToggleWalkMode();
        }
    }

    /// <summary>
    /// VATS 3D, fatia 3: the shot queue. On a turn beside a creature with AP for two aimed blows, clicking the torso and
    /// the head queues both without rolling or spending AP; a third that the AP cannot pay for is refused; Backspace
    /// drops the last one. Executing closes VATS and plays the queue one shot at a time after each animation, each
    /// checked again by the rules: every shot is either struck for its own AP or dropped (the target already down).
    /// </summary>
    private async Task CheckVatsQueue()
    {
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode; _checkingNavigation = true; _combatEncounters = false;
        byte[]? checkpointBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        try
        {
            ResetWalker(); if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk(); UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            PreviewObject creature = _layout.Objects.Where(o => WorldSession.EncounterPids.Contains(o.Source.Header.Pid) && o.Source.Header.Elevation == _campaign!.Location.Elevation
                    && Enumerable.Range(0, 6).Any(d => FalloutGrid.Neighbor(o.Source.Header.Tile, d) is int n && _reachable!.Distance(n) >= 0))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _campaign!.Location.Hex)).ThenBy(o => o.Source.Offset).First();
            string key = creature.Source.Key;
            _combatSeed = 2028;
            StartCombat(new CombatEncounter(_campaign!.Location, new[] { key }, "player"));
            CombatantState player = _combat!.Get("player"), foe = _combat.Get(key);
            int cost = CombatSession.AttackCost(player, HitLocation.Torso);
            // A turn beside the creature. The default character has 7 AP and an aimed punch costs 4, so (as the Bloco C checks do)
            // the fixture gives this turn 2 × cost + 1 AP: room for two queued blows and a refused third.
            for (int guard = 0; guard < 200; guard++)
            {
                if (_combat == null) throw new InvalidDataException($"VATS queue: the fight ended first (max AP {player.Stats.MaxActionPoints}, aimed cost {cost}, player HP {player.HitPoints}, foe alive {foe.Alive}).");
                if (_combat.Active is { IsPlayer: false }) { UpdateCombat(EnemyTurnDelay); continue; }
                bool beside = _combat.Preview(CombatActionProposal.Attack("player", key, HitLocation.Torso)).Status == CombatActionStatus.Ready;
                if (beside) { player.ActionPoints = 2 * cost + 1; break; }
                CombatActionPreview plain = _combat.Preview(CombatActionProposal.Attack("player", key));
                if (!beside && plain.Status == CombatActionStatus.OutOfRange && player.StepsAffordable(1) > 0
                    && _combat.Movement.Path(player, h => FalloutGrid.Distance(h, foe.Hex) <= player.Weapon.Range) is { Length: > 0 } path)
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move("player", path[player.StepsAffordable(path.Length) - 1])));
                else ApplyCombatResult(_combat.Execute(CombatActionProposal.EndTurn("player")));
            }
            if (_combat?.Active != player || player.ActionPoints < 2 * cost) throw new InvalidDataException("VATS queue: no turn beside the creature with AP for two aimed blows.");
            int before = player.ActionPoints, logBefore = _combat.Log.OfType<AttackResolved>().Count(a => a.AttackerId == "player");

            OpenCalledShot(foe);
            await Frames(2);
            VatsView view = _calledShot ?? throw new InvalidDataException("VATS queue: VATS did not open.");
            view.ButtonFor(HitLocation.Torso).EmitSignal(Button.SignalName.Pressed);
            view.ButtonFor(HitLocation.Head).EmitSignal(Button.SignalName.Pressed);
            if (view.QueuedCount != 2 || player.ActionPoints != before || !view.QueueText.Contains($"restam {before - 2 * cost}"))
                throw new InvalidDataException($"VATS queue: two clicks did not queue two shots without spending AP: {view.QueuedCount}, '{view.QueueText}'.");
            if (before - 2 * cost < cost)
            {
                view.ButtonFor(HitLocation.Torso).EmitSignal(Button.SignalName.Pressed);
                if (view.QueuedCount != 2 || !view.ButtonFor(HitLocation.Torso).Disabled || !view.ButtonFor(HitLocation.Torso).TooltipText.Contains("sem AP"))
                    throw new InvalidDataException($"VATS queue: a shot the AP cannot pay for was queued or not marked ('{view.ButtonFor(HitLocation.Torso).TooltipText}').");
            }
            view.UnqueueRequested!.Invoke();
            if (view.QueuedCount != 1) throw new InvalidDataException("VATS queue: Backspace did not drop the last shot.");
            view.ButtonFor(HitLocation.Head).EmitSignal(Button.SignalName.Pressed);
            if (view.QueuedCount != 2 || !view.ButtonFor(HitLocation.Head).Text.Contains("×1")) throw new InvalidDataException($"VATS queue: re-queued head missing ('{view.ButtonFor(HitLocation.Head).Text}').");
            if (_capture != null) { await Frames(20); await Capture(Path.ChangeExtension(_capture, "vats-queue.png")); }

            view.ExecuteButton.EmitSignal(Button.SignalName.Pressed);
            if (_calledShot != null || GetViewport().GetCamera3D() != _camera) throw new InvalidDataException("VATS queue: executing did not close VATS.");
            for (int frame = 0; frame < 900 && VatsQueueBusy; frame++) await Frames(1);
            if (VatsQueueBusy) throw new InvalidDataException("VATS queue: the queue never finished playing.");
            AttackResolved[] shots = _combat!.Log.OfType<AttackResolved>().Where(a => a.AttackerId == "player").Skip(logBefore).ToArray();
            bool dropped = shots.Length == 1 && !foe.Alive;
            if (!(shots.Length == 2 || dropped) || shots[0].Location != HitLocation.Torso || (shots.Length == 2 && shots[1].Location != HitLocation.Head)
                || shots.Any(a => a.TargetId != key || a.ActionPointsSpent != cost) || (foe.Alive && before - player.ActionPoints != shots.Length * cost))
                throw new InvalidDataException($"VATS queue: played {shots.Length} shot(s) [{string.Join(", ", shots.Select(a => a.Location))}], AP {before}→{player.ActionPoints}, foe alive {foe.Alive}.");
            GD.Print($"VATS_QUEUE_OK: queued torso + head on {key} for {2 * cost} of {before} AP without rolling, refused what AP could not pay, Backspace dropped the last; executing played "
                + $"{string.Join(" then ", shots.Select(a => $"{a.Location} {(a.Hit ? "hit" : "miss")} ({a.Chance}%)"))}{(dropped ? ", the head dropped (target down)" : "")}.");
        }
        finally
        {
            _vatsRun.Clear();
            _combatSeed = null; DiscardCombat(); _combatEncounters = encounters; _checkingNavigation = checking;
            if (checkpointBefore != null) File.WriteAllBytes(CheckpointPath, checkpointBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            ResetWalker(); if (_walkMode != walking) ToggleWalkMode();
        }
    }
}
