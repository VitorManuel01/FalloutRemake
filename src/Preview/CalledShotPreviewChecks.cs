using System;
using System.Collections.Generic;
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
            // A creature the blow cannot reach opens no VATS: the log says "Alvo fora de alcance".
            for (int guard = 0; guard < 50 && _combat?.Active is { IsPlayer: false }; guard++) UpdateCombat(EnemyTurnDelay);
            bool outOfRangeChecked = false;
            if (_combat?.Active == player && _combat.Preview(CombatActionProposal.Attack("player", key, HitLocation.Torso)).Status == CombatActionStatus.OutOfRange)
            {
                OpenCalledShot(foe);
                if (_calledShot != null || !_hud.CombatLogText.Contains("Alvo fora de alcance"))
                    throw new InvalidDataException($"VATS opened on a creature out of reach, or the log did not say so: '{_hud.CombatLogText}'.");
                outOfRangeChecked = true;
            }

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
            GD.Print($"CALLED_SHOT_OK: {(outOfRangeChecked ? "out of reach it opened nothing and logged 'Alvo fora de alcance'; " : "")}Ctrl+click on {key} opened the eight CE locations with the fight's odds (torso {torso}%, eyes {eyes}%) at {cost} AP; cancelling spent nothing; the eyes were struck for {cost} AP ({(attack.Hit ? "hit" : "miss")}, roll {attack.Roll}).");
        }
        finally
        {
            _combatSeed = null; DiscardCombat(); _combatEncounters = encounters; _checkingNavigation = checking;
            if (checkpointBefore != null) File.WriteAllBytes(CheckpointPath, checkpointBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            ResetWalker(); if (_walkMode != walking) ToggleWalkMode();
        }
    }

    /// <summary>
    /// VATS 3D, fatia 2: with the 10mm pistol (as the Bloco C checks wield it) in a fight with the nearest creatures, the
    /// targets VATS cycles through are exactly those the shot can reach; ←/→ moves between two of them without leaving
    /// VATS or spending AP (same camera, the aimed part kept, labels hidden while the camera moves and fixed once it
    /// stops), and choosing the eyes strikes the one switched to.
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
            string[] keys = _layout.Objects.Where(o => WorldSession.EncounterPids.Contains(o.Source.Header.Pid) && o.Source.Header.Elevation == _campaign!.Location.Elevation)
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _campaign!.Location.Hex)).ThenBy(o => o.Source.Offset).Take(4).Select(o => o.Source.Key).ToArray();
            var data = new GameData(_directory!);
            var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
            var gunData = WeaponPrototypeData.Read(prototypes.Get(8));
            var pistol = CombatWeapon.Primary("Pistola 10mm", gunData, AmmoPrototypeData.Read(prototypes.Get(29)), gunData.AmmoCapacity);
            _combatSeed = 2027;
            _combatWeapon = NamedWeapon(pistol);
            _combat = _campaign!.BeginCombat(new CombatEncounter(_campaign.Location, keys, "player"), pistol, new SeededCombatRandom(2027));
            AttachThrownClassifier(_combat);
            OpenCombatView("VATS QA: troca de alvo");
            CombatantState player = _combat.Get("player");
            for (int guard = 0; guard < 200 && _combat?.Active is { IsPlayer: false }; guard++) UpdateCombat(EnemyTurnDelay);
            if (_combat?.Active != player) throw new InvalidDataException("VATS targets: no player turn.");
            if (_combatWeapon.Name.StartsWith("PID ", StringComparison.Ordinal)) throw new InvalidDataException($"VATS targets: the weapon is named '{_combatWeapon.Name}'.");
            List<CombatantState> targets = VatsTargets(player);
            var foes = _combat.Combatants.Where(c => !c.PlayerControlled && c.Alive).ToArray();
            foreach (CombatantState foe in foes)
            {
                CombatActionStatus status = _combat.Preview(CombatActionProposal.Attack("player", foe.Id, HitLocation.Torso)).Status;
                bool reachable = status is CombatActionStatus.Ready or CombatActionStatus.NotEnoughActionPoints;
                if (targets.Contains(foe) != reachable) throw new InvalidDataException($"VATS targets: {foe.Id} listed {targets.Contains(foe)} though its shot is {status}.");
            }
            if (targets.Count < 2) throw new InvalidDataException($"VATS targets: only {targets.Count} of {foes.Length} creatures reachable by the pistol.");
            string first = targets[0].Id, second = targets[1].Id;
            int before = player.ActionPoints;

            OpenCalledShot(targets[0]);
            VatsView view = _calledShot ?? throw new InvalidDataException("VATS targets: VATS did not open.");
            for (int frame = 0; frame < 300 && !view.Revealed; frame++) await Frames(1);
            if (!view.Revealed || _vatsFoeId != first || !view.TargetText.Contains($"/{targets.Count}"))
                throw new InvalidDataException($"VATS targets: opened on {_vatsFoeId}, header '{view.TargetText}', revealed {view.Revealed}.");
            // The labels stay where they were placed while the creature (paused) and the camera (settled) stay still.
            Vector2 placed = view.LabelPosition(HitLocation.Head);
            await Frames(20);
            if (view.LabelPosition(HitLocation.Head) != placed) throw new InvalidDataException($"VATS targets: the head label moved {placed} → {view.LabelPosition(HitLocation.Head)}.");
            Camera3D? camera = GetViewport().GetCamera3D();
            view.ButtonFor(HitLocation.Eyes).EmitSignal(Control.SignalName.FocusEntered);
            view.NextTargetButton.EmitSignal(Button.SignalName.Pressed);
            if (view.Revealed) throw new InvalidDataException("VATS targets: the labels stayed up while the camera moved.");
            for (int frame = 0; frame < 300 && !view.Revealed; frame++) await Frames(1);
            if (_vatsFoeId != second || _calledShot != view || GetViewport().GetCamera3D() != camera || player.ActionPoints != before)
                throw new InvalidDataException($"VATS targets: switching left VATS, changed camera or spent AP (foe {_vatsFoeId}, AP {player.ActionPoints}/{before}).");
            if (view.HighlightedLocation != HitLocation.Eyes) throw new InvalidDataException($"VATS targets: the aimed part was not kept ({view.HighlightedLocation}).");
            foreach (HitLocation location in VatsAnatomy.Locations)
            {
                CombatActionPreview odds = _combat.Preview(CombatActionProposal.Attack("player", second, location));
                string text = view.ButtonFor(location).Text;
                if (odds.ToHit is { } hit && !text.Contains($"{hit.Chance}%")) throw new InvalidDataException($"VATS targets: {location} shows '{text}', the rules {hit.Chance}%.");
            }
            if (_capture != null) { await Frames(10); await Capture(Path.ChangeExtension(_capture, "vats-switch.png")); }
            CombatActionPreview eyes = _combat.Preview(CombatActionProposal.Attack("player", second, HitLocation.Eyes));
            if (eyes.Status != CombatActionStatus.Ready) throw new InvalidDataException($"VATS targets: the eyes of {second} are {eyes.Status}.");
            view.ButtonFor(HitLocation.Eyes).EmitSignal(Button.SignalName.Pressed);
            view.ExecuteButton.EmitSignal(Button.SignalName.Pressed);
            AttackResolved attack = _combat!.Log.OfType<AttackResolved>().Last(a => a.AttackerId == "player");
            if (_calledShot != null || attack.TargetId != second || attack.Location != HitLocation.Eyes || attack.Chance != eyes.ToHit!.Chance)
                throw new InvalidDataException($"VATS targets: the switched target was not the one struck ({attack.TargetId}, {attack.Location}, {attack.Chance}%).");
            for (int frame = 0; frame < 900 && VatsQueueBusy; frame++) await Frames(1);
            if (VatsQueueBusy || GetViewport().GetCamera3D() != _camera || Engine.TimeScale != 1) throw new InvalidDataException("VATS targets: the playback did not hand back the isometric camera.");
            GD.Print($"VATS_TARGETS_OK: with '{_combatWeapon.Name}' VATS listed the {targets.Count} of {foes.Length} creatures the shot reaches, opened on {first} with fixed labels, "
                + $"stepped to {second} without spending AP or leaving VATS, kept the eyes, and struck {second}'s eyes at {eyes.ToHit!.Chance}% ({(attack.Hit ? "hit" : "miss")}).");
        }
        finally
        {
            _vatsRun.Clear();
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
            Camera3D? playback = GetViewport().GetCamera3D();
            if (_calledShot != null || playback == _camera || playback?.Projection != Camera3D.ProjectionType.Perspective || _hud.Visible)
                throw new InvalidDataException("VATS queue: executing did not close the aiming view and play through the VATS camera.");
            for (int frame = 0; frame < 900 && VatsQueueBusy; frame++) await Frames(1);
            if (VatsQueueBusy) throw new InvalidDataException("VATS queue: the queue never finished playing.");
            if (GetViewport().GetCamera3D() != _camera || !_hud.Visible || Engine.TimeScale != 1) throw new InvalidDataException("VATS queue: the playback did not restore the isometric camera, HUD and speed.");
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

    /// <summary>
    /// VATS 3D, fatia 4: the kill cam. With the creature at 1 HP (a fixture, as the overwatch check does) and four
    /// aimed torso blows queued, the playback runs through the VATS camera; the blow that downs the creature slows the
    /// presentation (Engine.TimeScale) and the shots after it are dropped by the rules' recheck. When it is over, the
    /// isometric camera, the HUD and full speed are back, and the AP spent is exactly the blows actually struck.
    /// </summary>
    private async Task CheckVatsKillCam()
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
            _combatSeed = 2031;
            StartCombat(new CombatEncounter(_campaign!.Location, new[] { key }, "player"));
            CombatantState player = _combat!.Get("player"), foe = _combat.Get(key);
            int cost = CombatSession.AttackCost(player, HitLocation.Torso);
            for (int guard = 0; guard < 200; guard++)
            {
                if (_combat == null) throw new InvalidDataException("VATS kill cam: the fight ended first.");
                if (_combat.Active is { IsPlayer: false }) { UpdateCombat(EnemyTurnDelay); continue; }
                bool beside = _combat.Preview(CombatActionProposal.Attack("player", key, HitLocation.Torso)).Status == CombatActionStatus.Ready;
                if (beside) { player.ActionPoints = 4 * cost; foe.HitPoints = 1; break; }
                CombatActionPreview plain = _combat.Preview(CombatActionProposal.Attack("player", key));
                if (plain.Status == CombatActionStatus.OutOfRange && player.StepsAffordable(1) > 0
                    && _combat.Movement.Path(player, h => FalloutGrid.Distance(h, foe.Hex) <= player.Weapon.Range) is { Length: > 0 } path)
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move("player", path[player.StepsAffordable(path.Length) - 1])));
                else ApplyCombatResult(_combat.Execute(CombatActionProposal.EndTurn("player")));
            }
            if (_combat?.Active != player || foe.HitPoints != 1) throw new InvalidDataException("VATS kill cam: no turn beside the creature.");
            int before = player.ActionPoints;
            CombatSession fight = _combat;
            int logBefore = fight.Log.OfType<AttackResolved>().Count(a => a.AttackerId == "player");

            // The kill cam is presentation: it plays only when combat is animated (as the animation-gate checks force it).
            _forceCombatAnimation = true;
            for (int frame = 0; frame < 600 && CombatAnimationBlocksInput; frame++) await Frames(1);
            OpenCalledShot(foe);
            await Frames(2);
            VatsView view = _calledShot ?? throw new InvalidDataException($"VATS kill cam: VATS did not open (busy {CombatAnimationBlocksInput}).");
            for (int i = 0; i < 4; i++) view.ButtonFor(HitLocation.Torso).EmitSignal(Button.SignalName.Pressed);
            if (view.QueuedCount != 4) throw new InvalidDataException($"VATS kill cam: queued {view.QueuedCount} of 4 torso blows.");
            _vatsSlowMotionSeen = false;
            bool captured = false;
            view.ExecuteButton.EmitSignal(Button.SignalName.Pressed);
            for (int frame = 0; frame < 1500 && VatsQueueBusy; frame++)
            {
                if (_capture != null && !captured && Engine.TimeScale < 1 && Time.GetTicksMsec() + 1200 < _vatsKillCamUntil)
                {
                    await Frames(12);
                    await Capture(Path.ChangeExtension(_capture, "vats-killcam.png"));
                    captured = true;
                }
                await Frames(1);
            }
            AttackResolved[] shots = fight.Log.OfType<AttackResolved>().Where(a => a.AttackerId == "player").Skip(logBefore).ToArray();
            if (VatsQueueBusy) throw new InvalidDataException("VATS kill cam: the playback never ended.");
            if (foe.Alive) throw new InvalidDataException($"VATS kill cam: four blows at 1 HP did not down the creature ({string.Join(", ", shots.Select(a => a.Hit ? "hit" : "miss"))}); pick another seed.");
            if (!_vatsSlowMotionSeen) throw new InvalidDataException("VATS kill cam: the killing blow was not played in slow motion.");
            // Seed 2031 downs it on the second blow, so the recheck must drop the last two.
            if (shots.Length >= 4 || !shots[^1].Hit || shots.Take(shots.Length - 1).Any(a => a.Hit) || shots.Any(a => a.ActionPointsSpent != cost))
                throw new InvalidDataException($"VATS kill cam: blows after the kill were struck ({string.Join(", ", shots.Select(a => a.Hit ? "hit" : "miss"))}).");
            if (GetViewport().GetCamera3D() != _camera || Engine.TimeScale != 1 || _vatsCamera != null)
                throw new InvalidDataException($"VATS kill cam: after the playback camera {GetViewport().GetCamera3D()?.Name}, time scale {Engine.TimeScale}.");
            if (_combat == fight && before - player.ActionPoints != shots.Length * cost)
                throw new InvalidDataException($"VATS kill cam: AP {before}→{player.ActionPoints} for {shots.Length} blow(s).");
            GD.Print($"VATS_KILLCAM_OK: four torso blows queued on {key} at 1 HP; the playback ran through the VATS camera, blow {shots.Length} downed it in slow motion "
                + $"(time scale {VatsKillCamTimeScale}), the other {4 - shots.Length} were dropped by the rules' recheck, and the isometric camera, HUD and full speed came back.");
        }
        finally
        {
            _vatsRun.Clear(); _forceCombatAnimation = false;
            _combatSeed = null; DiscardCombat(); _combatEncounters = encounters; _checkingNavigation = checking;
            Engine.TimeScale = 1;
            if (checkpointBefore != null) File.WriteAllBytes(CheckpointPath, checkpointBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            ResetWalker(); if (_walkMode != walking) ToggleWalkMode();
        }
    }

    /// <summary>
    /// VATS 3D on Mr. Handy (Klamath Canyon, kcrob): the manipulators, motivators (its jet), regulator, sensors and CPU each
    /// light their own part of the FO4 model. With --capture, one picture per part.
    /// </summary>
    private async Task CheckVatsHandy()
    {
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        if (_campaign?.CurrentMap != PrologueWorldMap.Canyon) throw new InvalidDataException($"VATS Mr. Handy: started on map {_campaign?.CurrentMap}, not the Canyon.");
        PreviewObject robot = _layout!.Objects.Single(o => o.Source.Header.Tile == 18472 && o.Source.Header.Pid == KlamathCreatureCatalog.MrHandyPid);
        if (!_walkMode) ToggleWalkMode();
        if (RequestWalk(18670).Status != RouteStatus.Ready) throw new InvalidDataException("VATS Mr. Handy: no route to the robot.");
        _walker!.Advance(2000); UpdateWalkerPosition(); RefreshReachability();
        var data = new GameData(_directory!);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var gunData = WeaponPrototypeData.Read(prototypes.Get(8));
        var pistol = CombatWeapon.Primary("Pistola 10mm", gunData, AmmoPrototypeData.Read(prototypes.Get(29)), gunData.AmmoCapacity);
        _combatWeapon = NamedWeapon(pistol);
        _combat = _campaign.BeginCombat(new CombatEncounter(_campaign.Location, new[] { robot.Source.Key }, "player"), pistol, new SeededCombatRandom(2030));
        AttachThrownClassifier(_combat);
        OpenCombatView("VATS QA: Mr. Handy");
        CombatantState player = _combat.Get("player");
        for (int guard = 0; guard < 200 && _combat?.Active is { IsPlayer: false }; guard++) UpdateCombat(EnemyTurnDelay);
        if (_combat?.Active != player) throw new InvalidDataException("VATS Mr. Handy: no player turn.");
        player.ActionPoints = Math.Max(player.ActionPoints, 10);
        OpenCalledShot(_combat.Get(robot.Source.Key));
        VatsView view = _calledShot ?? throw new InvalidDataException($"VATS Mr. Handy: VATS did not open ({_hud.CombatLogText}).");
        for (int frame = 0; frame < 300 && !view.Revealed; frame++) await Frames(1);
        if (_vatsTarget?.Slots is not { } slots) throw new InvalidDataException("VATS Mr. Handy: no anatomy.");
        // combat.msg 1170s on Mr. Handy's own rig: arms on its three hanging arms, motivators on the jet, regulator on the ring.
        if (!slots[HitLocation.LeftArm].SequenceEqual(new[] { VatsBodySlot.HandyArm0, VatsBodySlot.HandyArm1 }) || !slots[HitLocation.RightArm].SequenceEqual(new[] { VatsBodySlot.HandyArm2 }) || !slots[HitLocation.RightLeg].SequenceEqual(new[] { VatsBodySlot.Pelvis })
            || !slots[HitLocation.Groin].SequenceEqual(new[] { VatsBodySlot.Ring }) || !slots[HitLocation.Eyes].SequenceEqual(new[] { VatsBodySlot.Eyes }))
            throw new InvalidDataException($"VATS Mr. Handy: parts {string.Join("; ", slots.Select(kv => $"{kv.Key}={string.Join(",", kv.Value)}"))}.");
        foreach (HitLocation location in new[] { HitLocation.LeftArm, HitLocation.RightArm, HitLocation.RightLeg, HitLocation.Groin, HitLocation.Eyes })
        {
            view.ButtonFor(location).EmitSignal(Control.SignalName.FocusEntered);
            if (_capture != null) { await Frames(6); await Capture(Path.ChangeExtension(_capture, $"vats-handy-{location}.png")); }
        }
        GD.Print($"VATS_HANDY_OK: Mr. Handy's manipulators sit on its hanging arms, its motivators on the jet, its regulator on the ring and its sensors on the eye stalks ('{view.LocationLabel(HitLocation.RightLeg)}', '{view.LocationLabel(HitLocation.Groin)}').");
        CloseCalledShot();
        DiscardCombat();
    }
}
