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
    private async Task CheckBlocoB()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? fileBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode,
            inspection = _hud.InspectionVisible, traps = _trapsInChecks;
        ICombatRandom? trapRandom = _trapRandom;
        Func<int>? camOverride = _cameronRollOverride;

        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task WaitUntil(Func<bool> done, int maxMs = 30000)
        {
            ulong started = Time.GetTicksMsec();
            while (!done() && Time.GetTicksMsec() - started < (ulong)maxMs)
                await Frames(1);
        }

        try
        {
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            StartWithCharacter(PlayerCharacter.Neutral);
            _hud.SetInspectionVisible(false);
            _combatEncounters = false;
            _checkingNavigation = false;
            if (!_walkMode) ToggleWalkMode();

            // 1. #1: Mid-step walk redirection and mid-run click redirection preserve smoothness and running state.
            int destA = Enumerable.Range(0, 40000).Where(h => _reachable!.Distance(h) == 7 && !_navigation!.IsExit(h)).First();
            int destB = Enumerable.Range(0, 40000).Where(h => _reachable!.Distance(h) == 6 && !_navigation!.IsExit(h) && h != destA).Last();

            Assert(RequestWalk(destA).Status == RouteStatus.Ready && _walker!.Moving, "#1: Initial walk failed to start.");
            await WaitUntil(() => !_walker!.Moving || (_walker.Progress > 0.15 && _walker.Progress < 0.85));
            Assert(_walker!.Moving && _walker.Progress > 0.15 && _walker.Progress < 0.85, "#1: Failed to capture mid-step walk window.");

            Vector3 posBeforeRedirect = _walkerNode!.Position;
            int committedNext = _walker.NextHex;
            HexRoute redirectWalk = RequestWalk(destB);
            Assert(redirectWalk.Status == RouteStatus.Ready && _walker.Moving, "#1: Mid-step redirect did not succeed.");
            Assert(_walker.NextHex == committedNext && _walker.RemainingRoute[^1] == destB,
                "#1: Mid-step redirect failed to keep in-flight step or target destB.");
            Assert(_walkerNode.Position.DistanceTo(posBeforeRedirect) < 0.001f,
                "#1: Mid-step redirect jumped visual marker position.");

            SetPlayerRunning(true);
            await Frames(2);
            Assert(PlayerRunning, "#1: Expected active run before mid-run redirection.");

            _focus = _walkerNode.Position; _camera.Size = 24; UpdateCamera();
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            int runTarget = Enumerable.Range(0, 40000)
                .Where(h => h != destB && _navigation!.Walkable(h) && !_navigation.IsExit(h)
                    && _navigation.FindRoute(committedNext, h).Status == RouteStatus.Ready
                    && FalloutGrid.Distance(_walker.CurrentHex, h) is >= 4 and <= 7)
                .First(h =>
                {
                    Vector2 s = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(h) - _layout!.Origin, .01f));
                    var obj = InteractionObjectAtScreen(s);
                    return GetViewport().GetVisibleRect().HasPoint(s) && !_hud.MouseOverPanelAt(s)
                        && GroundHexAtScreen(s) == h && obj?.Kind != PreviewKind.Door && (obj == null || !IsContainer(obj));
                });
            Vector2 runClick = _camera.UnprojectPosition(Point(FalloutGrid.HexCenter(runTarget) - _layout!.Origin, .01f));
            using (var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, Position = runClick })
                _UnhandledInput(click);
            Assert(_walker!.Moving && PlayerRunning && _walker.RemainingRoute[^1] == runTarget,
                "#1: Mid-run movement click did not redirect cleanly while preserving PlayerRunning.");

            await WaitUntil(() => !_walker.Moving && (_playerRig?.Moving ?? 0) <= 0 && (_playerRig?.Lag.Length() ?? 0) < 0.001f);
            Assert(!_walker.Moving && _walker.CurrentHex == runTarget && !PlayerRunning,
                "#1: Redirected run did not settle cleanly at runTarget with PlayerRunning cleared.");

            // 2. #22: Skilldex HudSneak button toggles Sneak and plays Sneak_Idle / Walk_Sneak animations.
            var skilldexBtn = (BaseButton)_hud.FindChild("HudSkilldex", true, false);
            Assert(!skilldexBtn.Disabled, "#22: HudSkilldex button disabled.");
            skilldexBtn.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            var hudSneakBtn = _modularWindow?.FindChild("HudSneak", true, false) as BaseButton;
            Assert(hudSneakBtn != null && !hudSneakBtn.Disabled, "#22: HudSneak button missing or disabled in Skilldex.");
            hudSneakBtn!.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            Assert(_campaign.Sneaking && !InspectorOpen, "#22: Clicking HudSneak did not enable Sneak mode and close Skilldex.");
            Assert(_playerRig?.Player?.CurrentAnimation == "Sneak_Idle",
                $"#22: Expected Sneak_Idle while standing sneaky, got '{_playerRig?.Player?.CurrentAnimation}'.");

            var sneakReach = _navigation!.ReachableFrom(_walker.CurrentHex);
            int sneakWalkHex = Enumerable.Range(0, 40000).Where(h => sneakReach.Distance(h) == 4 && !_navigation.IsExit(h)).First();
            Assert(RequestWalk(sneakWalkHex, preserveRun: false).Status == RouteStatus.Ready, "#22: Sneak walk failed.");
            bool sawSneakWalk = false;
            ulong sneakWatchStart = Time.GetTicksMsec();
            while (_walker.Moving && Time.GetTicksMsec() - sneakWatchStart < 8000)
            {
                await Frames(1);
                if (_playerRig?.Player?.CurrentAnimation == "Walk_Sneak") sawSneakWalk = true;
            }
            Assert(!_walker.Moving && _walker.CurrentHex == sneakWalkHex && sawSneakWalk,
                "#22: Walking in Sneak mode did not play Walk_Sneak animation.");
            await WaitUntil(() => (_playerRig?.Moving ?? 0) <= 0 && (_playerRig?.Lag.Length() ?? 0) < 0.001f);

            skilldexBtn.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            ((BaseButton)_modularWindow!.FindChild("HudSneak", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            Assert(!_campaign.Sneaking && _playerRig?.Player?.CurrentAnimation == "Idle",
                $"#22: Toggling HudSneak off did not restore Idle, got '{_playerRig?.Player?.CurrentAnimation}'.");

            // 3. #33 (Part 1, Elev 0): Exploration objectives highlight separated from loot highlights.
            PreviewObject firstDoor = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset);
            PreviewObject pot = _layout.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            PreviewObject elev0Exit = _layout.Objects.First(o => o.Kind == PreviewKind.Exit
                && _campaign.PreviewExitAt(0, o.Source.Header.Tile).Status is ExitStatus.Ready or ExitStatus.ExternalMap);

            RefreshInteractionHighlights(true);
            Assert(_interactionObjectives!.HighlightedIds.Contains(firstDoor.Source.Key)
                && !_interactionGold!.HighlightedIds.Contains(firstDoor.Source.Key)
                && !_interactionDull!.HighlightedIds.Contains(firstDoor.Source.Key),
                "#33: Door must highlight in exploration objectives layer only.");
            Assert(_interactionObjectives.HighlightedIds.Contains(elev0Exit.Source.Key)
                && _exitHighlightMarkers?.Visible == true,
                "#33: Valid visible exit must highlight in exploration objectives layer while Alt is held.");
            Assert(_interactionGold!.HighlightedIds.Contains(pot.Source.Key)
                && !_interactionObjectives.HighlightedIds.Contains(pot.Source.Key),
                "#33: Loot container must remain in gold loot layer.");
            RefreshInteractionHighlights(false);
            Assert(_interactionObjectives.HighlightedIds.Count == 0 && _interactionGold.HighlightedIds.Count == 0
                && _interactionDull!.HighlightedIds.Count == 0 && _exitHighlightMarkers?.Visible != true,
                "#33: Releasing Alt did not clear objective/loot highlights and exit pads.");

            // 4. #14 & #15: Walk onto elevation 0 -> elevation 1 exit without pressing Enter; arrive cleanly at Area 2 with zero origin walk-in.
            Assert(RequestWalk(24508, preserveRun: true).Status == RouteStatus.Ready, "#14: Route to first door failed.");
            await WaitUntil(() => !_walker!.Moving);
            Assert(!_walker!.Moving && _walker.CurrentHex == 24508, "#14: Timed out reaching first door.");
            Assert(UseDoor(firstDoor.Source.Key) == DoorUseStatus.Ready, "#14: Opening first door failed.");
            FinishDoorAnimation(firstDoor.Source.Key);

            string templeDoorKey = _doors!.TempleDoor!.SourceKey;
            PreviewObject templeDoor = _layout.Objects.Single(o => o.Source.Key == templeDoorKey);
            HexReachability r0 = _navigation!.ReachableFrom(_walker!.CurrentHex);
            int approachSecond = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(templeDoor.Source.Header.Tile, d))
                .Where(h => h.HasValue && r0.Distance(h.Value) >= 0 && !_navigation.IsExit(h.Value))
                .Select(h => h!.Value).OrderBy(r0.Distance).First();
            Assert(RequestWalk(approachSecond, preserveRun: true).Status == RouteStatus.Ready, "#14: Route to TempleDoor failed.");
            await WaitUntil(() => !_walker.Moving);
            Assert(!_walker.Moving && _walker.CurrentHex == approachSecond, "#14: Timed out reaching TempleDoor.");
            SelectObject(templeDoor);
            UseSelectedLockpick();
            Assert(UseDoor(templeDoorKey) == DoorUseStatus.Ready,
                $"#14: Unlocking/opening TempleDoor failed (lock={LockpickStatus(templeDoorKey)}, door={DoorStatus(templeDoorKey)}).");

            r0 = _navigation!.ReachableFrom(_walker.CurrentHex);
            int toElev1ExitHex = _layout.Objects.Where(o => o.Kind == PreviewKind.Exit
                    && o.Source.State.GetValueOrDefault("destinationMap") == 3
                    && o.Source.State.GetValueOrDefault("destinationElevation") == 1
                    && r0.Distance(o.Source.Header.Tile) >= 0)
                .Select(o => o.Source.Header.Tile).OrderBy(r0.Distance).First();

            if (IsDoorAnimating(templeDoorKey)) await WaitUntil(() => !IsDoorAnimating(templeDoorKey), 3000);
            Assert(RequestWalk(toElev1ExitHex).Status == RouteStatus.Ready, "#14: Route to elevation 1 exit failed.");
            await WaitUntil(() => _elevation == 1, 10000);

            int expectedArea2Hex = IsRpu ? 29096 : 29097;
            Assert(_elevation == 1 && _campaign.Location.Elevation == 1 && _walker?.CurrentHex == expectedArea2Hex,
                $"#14: Automatic exit did not land on Area 2 hex {expectedArea2Hex} (got elev={_elevation}, hex={_walker?.CurrentHex}).");

            Vector3 spawnPos = _walkerNode!.Position;
            Assert(_playerRig != null && _playerRig.Lag.Length() < 0.001f
                && _playerRig.Model.Position.DistanceTo(new Vector3(0, _playerRig.Floor, 0)) < 0.001f,
                $"#15: Area 2 spawn carried residual lag ({_playerRig?.Lag}) or displaced model.");
            for (int f = 0; f < 12; f++)
            {
                await Frames(1);
                Assert(_playerRig!.Lag.Length() < 0.001f && _walkerNode.Position.DistanceTo(spawnPos) < 0.0001f
                    && _playerRig.Model.Position.DistanceTo(new Vector3(0, _playerRig.Floor, 0)) < 0.001f,
                    $"#15: Ghost walk displacement observed on Area 2 frame {f}.");
            }

            // 5. #33 (Part 2, Elev 1): Never reveal unperceived traps or secret sealed walls; reveal perceived traps only.
            RefreshInteractionHighlights(true);
            Assert(!_interactionObjectives.HighlightedIds.Any(id => id.StartsWith("trap:", StringComparison.Ordinal)),
                "#33: Alt spoiled undiscovered hidden traps on Area 2.");
            Assert(!_interactionObjectives.HighlightedIds.Any(id => id.StartsWith("passage:", StringComparison.Ordinal))
                && !_interactionGold.HighlightedIds.Any(id => id.Contains(BarrierOffset.ToString(), StringComparison.Ordinal)),
                "#33: Alt spoiled unblasted secret wall on Area 2.");
            RefreshInteractionHighlights(false);

            _trapsInChecks = true;
            _trapRandom = new FixedRandom(1);
            TempleTrap trap0 = _campaign.Traps.First(t => t.Trap.Elevation == 1 && t.Plate == TrapPlate.Hidden).Trap;
            int besideTrap = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(trap0.Tile, d)).OfType<int>()
                .First(h => _campaign.Current.Travel.CanArrive(_campaign.Location with { Elevation = 1, Hex = h }));
            _campaign.Current.Travel.Arrive(_campaign.Location with { Elevation = 1, Hex = besideTrap });
            ChangeElevation(1);
            TrapResult noticed = _campaign.EnterTrapHex(new FixedRandom(1));
            Assert(noticed.Events.Any(e => e.Kind == TrapEventKind.Noticed), "#33: Failed to trigger trap perception.");
            RefreshTrapPlates();
            RefreshInteractionHighlights(true);
            var perceivedTraps = _campaign.Traps.Where(t => t.Trap.Elevation == 1 && t.Plate != TrapPlate.Hidden).Select(t => t.Trap.Sid).ToArray();
            var trapHighlights = _interactionObjectives.HighlightedIds.Where(id => id.StartsWith("trap:", StringComparison.Ordinal)).ToArray();
            Assert(perceivedTraps.Length >= 1 && perceivedTraps.Length < 18
                && perceivedTraps.Contains(trap0.Sid)
                && perceivedTraps.All(sid => trapHighlights.Contains($"trap:{sid:X8}"))
                && trapHighlights.Length == perceivedTraps.Length,
                $"#33: Trap highlight mismatch (trap0={trap0.Sid:X8}, perceived=[{string.Join(",", perceivedTraps.Select(s => $"{s:X8}"))}], highlighted=[{string.Join(",", trapHighlights)}], plates={_trapPlates?.GetChildCount()}).");
            RefreshInteractionHighlights(false);

            // 6. #13: Live Cameron Speech acceptance starts natural departure automatically and detours around blocking player.
            var stairsTo2 = _campaign.Current.Map.ObjectLayers.Where(l => l.Elevation == 1).SelectMany(l => l.Objects)
                .First(o => ((o.Header.Fid >> 24) & 15) == 5 && o.State.TryGetValue("destinationMap", out int dm) && dm == 3
                    && o.State.TryGetValue("destinationElevation", out int de) && de == 2 && o.State.ContainsKey("destinationTile"));
            _campaign.Current.Travel.Arrive(new ActorLocation(3, 2, stairsTo2.State["destinationTile"], stairsTo2.State.GetValueOrDefault("destinationRotation", 0)));
            ChangeElevation(2);
            if (!_walkMode) ToggleWalkMode();

            PreviewObject gate = _layout!.Objects.Single(o => o.Source.Key == _doors!.InitialTempleGateKey);
            PreviewObject cameron = _layout.Objects.Single(o => o.Source.Offset == CameronOffset);
            int gateApproach = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(gate.Source.Header.Tile, d))
                .Where(h => h.HasValue && _reachable!.Distance(h.Value) >= 0 && !_navigation!.IsExit(h.Value))
                .Select(h => h!.Value).OrderBy(_reachable!.Distance).First();
            Assert(RequestWalk(gateApproach).Status == RouteStatus.Ready, "#13: Route to gate failed.");
            await WaitUntil(() => !_walker!.Moving);
            Assert(UseDoor(gate.Source.Key) == DoorUseStatus.Ready, "#13: Gate failed to open.");

            int camApproach = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(cameron.Source.Header.Tile, d))
                .Where(h => h.HasValue && _reachable!.Distance(h.Value) >= 0 && !_navigation!.IsExit(h.Value))
                .Select(h => h!.Value).OrderBy(_reachable!.Distance).First();
            Assert(RequestWalk(camApproach).Status == RouteStatus.Ready, "#13: Route to Cameron failed.");
            await WaitUntil(() => !_walker!.Moving);
            SelectObject(cameron);

            _cameronRollOverride = () => 1;
            OpenSpeechConsultation();
            await Frames(2);
            _speechWindow!.PressLiveOption(0); // Node002
            _speechWindow.PressLiveOption(0);  // Node003
            _speechWindow.PressLiveOption(1);  // Node014
            _speechWindow.PressLiveOption(0);  // Node015Pass
            _speechWindow.PressLiveOption(0);  // AcceptSpeech -> live auto playback!
            await Frames(2);

            Assert(_speechWindow == null && _campaign.TempleProgress?.Departure.Phase == NpcDeparturePhase.ToGate && _templeAutomatic,
                "#13: Live AcceptSpeech did not start Cameron's automatic departure.");

            StaticBody3D camBody = _bodies[cameron.Source.Key];
            Assert(!camBody.GetChildren().OfType<Label3D>().Any(l => l.Visible),
                "#13: Cameron departure showed an unwanted floating Label3D (e.g. 'NPC · saída').");
            if (_creatureModels.ContainsKey(cameron.Source.Key))
                Assert(camBody.Rotation.IsEqualApprox(Vector3.Zero),
                    $"#13: Cameron parent StaticBody3D rotated ({camBody.Rotation}) while 3D CreatureModel is attached.");

            int[] canonRoute = _campaign.InspectTempleNpcRoute(allowDetour: false).Tiles;
            int blockerHex = canonRoute[Math.Min(8, canonRoute.Length - 3)];
            Assert(RequestWalk(blockerHex, preserveRun: true).Status == RouteStatus.Ready, "#13: Player failed to walk to canonical blockerHex.");
            await WaitUntil(() => !_walker!.Moving);
            Assert(_walker!.CurrentHex == blockerHex && _templeAutomatic,
                $"#13: Walking to block Cameron cleared automatic playback (walkerHex={_walker!.CurrentHex}, blockerHex={blockerHex}, auto={_templeAutomatic}, phase={_campaign.TempleProgress?.Departure.Phase}).");

            bool sawDetour = false;
            if (_creatureModels.TryGetValue(cameron.Source.Key, out ActorRig? camRig) && IsInstanceValid(camRig.Model))
            {
                Vector3 prevModelWorld = camRig.Model.GlobalPosition;
                Vector3 prevBodyPos = camBody.Position;
                bool sawSubStepMotion = false, sawRunForward = false, sawAlignedFacing = false;
                const double smoothDt = 1.0 / 60.0;
                for (int frame = 0; frame < 60 && _campaign.TempleProgress!.Departure.Phase != NpcDeparturePhase.Hidden; frame++)
                {
                    AdvanceTemplePlayback(smoothDt);
                    UpdateCreatureFacing(smoothDt);
                    Assert(camBody.Rotation.IsEqualApprox(Vector3.Zero),
                        $"#13: Cameron parent StaticBody3D rotated mid-departure ({camBody.Rotation}).");
                    Assert(!camBody.GetChildren().OfType<Label3D>().Any(l => l.Visible),
                        "#13: Floating Label3D reappeared on Cameron during departure.");
                    PreviewObject stepCam = _layout!.Objects.Single(o => o.Source.Offset == CameronOffset);
                    Assert(stepCam.Source.Header.Tile != blockerHex,
                        $"#13: Cameron stepped onto player's blocking hex {blockerHex} during 60Hz departure.");
                    if (_campaign.TempleProgress!.Departure.DetourHex != null) sawDetour = true;
                    Vector3 curModelWorld = camRig.Model.GlobalPosition;
                    Vector3 deltaPos = curModelWorld - prevModelWorld;
                    deltaPos.Y = 0;
                    float dist = deltaPos.Length();
                    Assert(dist <= 0.22f,
                        $"#13: Cameron 3D model teleported {dist:0.000} units in a single 60Hz frame (frame {frame}).");
                    if (camBody.Position.IsEqualApprox(prevBodyPos) && dist > 0.02f)
                        sawSubStepMotion = true;
                    if (camRig.Player is { } camPlayer && camPlayer.IsPlaying() && camPlayer.CurrentAnimation == "RunForward")
                        sawRunForward = true;
                    if (frame >= 18 && dist > 0.02f)
                    {
                        Vector3 forward = -camRig.Model.GlobalTransform.Basis.Z;
                        forward.Y = 0;
                        if (forward.LengthSquared() > 1e-8f && forward.Normalized().Dot(deltaPos.Normalized()) > 0.7f)
                            sawAlignedFacing = true;
                    }
                    prevModelWorld = curModelWorld;
                    prevBodyPos = camBody.Position;
                }
                Assert(sawSubStepMotion, "#13: Cameron 3D model did not interpolate smoothly between discrete hex steps.");
                Assert(sawRunForward, $"#13: Cameron did not play RunForward while departing (clip={camRig.Player?.CurrentAnimation}).");
                Assert(sawAlignedFacing, "#13: Cameron 3D model facing disagreed with travel direction during departure.");
                if (_capture != null)
                {
                    _focus = camRig.Model.GlobalPosition; _camera.Size = 14; UpdateCamera();
                    await Frames(1);
                    await Capture(Path.ChangeExtension(_capture, "cameron-departure-run.png"));
                }
            }

            for (int tick = 0; tick < 240 && _campaign.TempleProgress!.Departure.Phase != NpcDeparturePhase.Hidden; tick++)
            {
                await Frames(1);
                AdvanceTemplePlayback(0.22);
                PreviewObject currentCam = _layout!.Objects.Single(o => o.Source.Offset == CameronOffset);
                Assert(currentCam.Source.Header.Tile != blockerHex,
                    $"#13: Cameron stepped onto player's blocking hex {blockerHex}.");
                Assert(!camBody.GetChildren().OfType<Label3D>().Any(l => l.Visible),
                    "#13: Floating Label3D appeared on Cameron during detour departure.");
                if (_campaign.TempleProgress!.Departure.DetourHex != null) sawDetour = true;
            }

            Assert(sawDetour, "#13: Live Cameron departure did not use a dynamic detour around the blocking player.");
            Assert(_campaign.TempleProgress!.Departure.Phase == NpcDeparturePhase.Hidden && !_templeAutomatic,
                $"#13: Cameron did not complete live departure to Hidden (phase={_campaign.TempleProgress!.Departure.Phase}, auto={_templeAutomatic}).");

            MapLayoutWriter.Verify(_map!);
            GD.Print("BLOCO_B_OK: mid-step/run route redirect (#1), live Cameron dynamic detour (#13), auto-exit on step (#14), clean Area 2 spawn without ghost walk (#15), HudSneak & sneak animations (#22), and separated Alt objective highlights without hidden spoilers (#33) verified.");
        }
        finally
        {
            SetTemplePlayback(false);
            ClearInteractionHighlights();
            CloseSpeechConsultation();
            CloseModularWindow();
            CloseBag();
            CloseLoot();
            _cameronRollOverride = camOverride;
            _trapsInChecks = traps;
            _trapRandom = trapRandom;
            _combatEncounters = encounters;
            _checkingNavigation = checking;
            CheckpointFile.Write(CheckpointPath, baseline);
            LoadCheckpoint();
            _hud.SetInspectionVisible(inspection);
            if (_walkMode != walking) ToggleWalkMode();
            if (fileBefore != null) File.WriteAllBytes(CheckpointPath, fileBefore);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
