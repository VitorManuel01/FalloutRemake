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
    private bool _talkingHeadTest;
    private Func<int>? _cameronRollOverride;

    private async Task CheckCameronTalkingHead()
    {
        if (_campaign == null || _directory == null || _mapCatalog == null)
            throw new InvalidDataException("Talking head check requires loaded Temple world.");

        void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidDataException(msg);
        }

        byte[] baseline = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
        string? priorSpeechFile = _speechCheckpointOverride;
        bool hadFile = File.Exists(SpeechCheckpointPath);
        byte[]? priorSpeechBytes = hadFile ? File.ReadAllBytes(SpeechCheckpointPath) : null;
        bool hadCheckpointFile = File.Exists(CheckpointPath);
        byte[]? priorCheckpointBytes = hadCheckpointFile ? File.ReadAllBytes(CheckpointPath) : null;
        bool priorInspection = InspectorOpen;

        bool priorChecking = _checkingNavigation;
        _checkingNavigation = true;

        void EnsureAtElevation2()
        {
            if (_campaign!.Location.Elevation == 2) return;
            var stairs = _map!.ObjectLayers.SelectMany(l => l.Objects)
                .First(o => o.State.TryGetValue("destinationMap", out int dm) && dm == 3
                    && o.State.TryGetValue("destinationElevation", out int de) && de == 2
                    && o.State.ContainsKey("destinationTile"));
            int destTile = stairs.State["destinationTile"];
            int destRot = stairs.State.GetValueOrDefault("destinationRotation", 0);
            WorldCheckpoint current = _campaign.Capture(_mapCatalog!.Source.Sha256);
            WorldCheckpoint atElev2 = current with
            {
                Areas = current.Areas.Select(a => a.Map == 3
                    ? a with { Location = new ActorLocation(3, 2, destTile, destRot) }
                    : a).ToArray()
            };
            CheckpointFile.Write(CheckpointPath, atElev2);
            LoadCheckpoint();
        }

        try
        {
            _hud.SetInspectionVisible(false);

            // 1. Test low-INT character without Speech tag (was previously blocked from talking to Cameron).
            var lowInt = PlayerCharacter.Create(
                "Ugluk",
                Special.From(new[] { 8, 5, 7, 4, 2, 7, 7 }),
                Array.Empty<CharacterTrait>(),
                new[] { CharacterSkill.Unarmed, CharacterSkill.MeleeWeapons, CharacterSkill.Outdoorsman },
                22,
                0);
            StartWithCharacter(lowInt);
            EnsureAtElevation2();

            var gate = _layout!.Objects.Single(o => o.Source.Key == _doors!.InitialTempleGateKey);
            var cameron = _layout.Objects.Single(o => o.Source.Offset == CameronOffset);
            int Approach(int hex) => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(hex, d))
                .Where(t => t.HasValue && _reachable!.Distance(t.Value) >= 0 && !_navigation!.IsExit(t.Value)).Select(t => t!.Value)
                .OrderBy(_reachable!.Distance).ThenBy(t => t).First();
            void Walk(int hex) { RequestWalk(hex); CompleteReadabilityWalk(); }

            Walk(Approach(gate.Source.Header.Tile));
            UseDoor(gate.Source.Key);
            Walk(Approach(cameron.Source.Header.Tile));
            if (ArchitectureActive)
            {
                _focus = Point(cameron.Position, 0); _camera.Size = 18; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                Vector2 upperChestScreen = _camera.UnprojectPosition(Point(cameron.Position, 1.55f));
                Assert(InteractionObjectAtScreen(upperChestScreen)?.Source.Key == cameron.Source.Key,
                    "Hovering/clicking Cameron above the waist (upper chest/head height) failed to select him.");
            }
            SelectObject(cameron);

            var speechBtn = (Button)_hud.FindChild("SpeechAction", true, false);
            Assert(speechBtn.Visible && !speechBtn.Disabled, "Low-INT non-Speech character should still be allowed to talk to Cameron.");

            OpenSpeechConsultation();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            Assert(_speechWindow != null && _speechWindow.Visible, "Talking Head dialogue window did not open.");
            Assert(_speechWindow!.ReadableLayout, "Talking Head dialogue layout was not readable.");
            Assert(_speechWindow!.HasTalkingHead, "Talking Head assets (cam*.frm / cave0001.frm) did not load.");
            Assert(_speechWindow!.CurrentVoiceKey == "CAM1", $"Expected CAM1 voice on Node001, got {_speechWindow.CurrentVoiceKey}.");
            Assert(_speechWindow.LastAudioSampleCount == 256266 && _speechWindow.LastAudioPeak > 1000 && _speechWindow.HasActiveLipSync,
                "CAM1 ACM audio or LIP sync did not decode cleanly.");
            // Backlog #4: the first three ACM blocks of CAM1 decode exactly as ffmpeg's interplayacm decoder does (libacm's
            // subband synthesis); the former decoder skipped most of it and sounded robotic.
            Assert(_speechWindow.LastAudioPrefixSha256 == "fb778bd0d0b1ea014cfc89b88b7c24594a98638f3b244e14bf4a015a0ee95ed3",
                $"CAM1 does not decode as the reference ACM decoder ({_speechWindow.LastAudioPrefixSha256}).");

            // Allow ~0.45s so CAM1 lip-sync advances into non-zero mouth frames and verify lip movement.
            bool sawOpenMouth = false;
            for (int tick = 0; tick < 12; tick++)
            {
                await ToSignal(GetTree().CreateTimer(0.05), SceneTreeTimer.SignalName.Timeout);
                if (_speechWindow.CurrentMouthFrame > 0) { sawOpenMouth = true; break; }
            }
            Assert(sawOpenMouth, "Talking Head mouth frame never animated from .lip sync during CAM1.");

            if (_capture != null)
                await Capture(Path.ChangeExtension(_capture, "cameron-talking-head.png"));

            // Low-INT Node001 -> Node002 ("Me got questions.") -> Node003 -> back to Node002 (L7 memory) -> Node007 -> ClosePrepared.
            Assert(_speechWindow.ReplyText.Contains("Ugluk"), "Cameron greeting did not substitute player name.");
            Assert(_speechWindow.LiveOptionCount == 3, "Expected 3 options at Node001.");
            _speechWindow.PressLiveOption(0); // 105 -> Node002
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow.CurrentVoiceKey == "CAM2" && _speechWindow.LastAudioSampleCount == 30712, "Node002 did not switch to CAM2.");
            Assert(_speechWindow.LiveOptionCount == 5, "Node002 should have 5 low-INT options initially.");

            // Test REVIEW toggle shows history with Cameron + Player lines and replay buttons.
            _speechWindow.ToggleReview();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow.ReviewVisible, "REVIEW overlay did not open.");
            _speechWindow.ToggleReview();

            _speechWindow.PressLiveOption(0); // 112 -> Node003 (CAM3)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow.CurrentVoiceKey == "CAM3" && _speechWindow.LiveOptionCount == 1,
                "Low-INT Node003 must play CAM3 and hide Speech persuasion.");

            _speechWindow.PressLiveOption(0); // 124 -> back to Node002 (L7 hidden!)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow.LiveOptionCount == 4, "Node002 did not remember AskedWhy (L7).");

            _speechWindow.PressLiveOption(3); // 116 -> Node007 (CAM7, L11=1)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow.CurrentVoiceKey == "CAM7" && _campaign.CameronState.Prepared, "Node007 did not set Prepared (L11=1).");

            _speechWindow.PressLiveOption(0); // [Done] -> ClosePrepared
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow == null, "Node007 [Done] did not close dialogue.");

            // Checkpoint save & reload must preserve L11=1 so returning opens Node008 (CAM8).
            CheckpointFile.Write(CheckpointPath, _campaign.Capture(_mapCatalog.Source.Sha256));
            LoadCheckpoint();
            Assert(_campaign.CameronState.Prepared, "Reloaded checkpoint lost Cameron L11 Prepared flag.");

            cameron = _layout!.Objects.Single(o => o.Source.Offset == CameronOffset);
            SelectObject(cameron);
            OpenSpeechConsultation();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow != null && _speechWindow.CurrentVoiceKey == "CAM8",
                $"Prepared return should enter Node008 (CAM8), got {_speechWindow?.CurrentVoiceKey}.");

            _speechWindow!.PressLiveOption(0); // 141 -> Node009 (CAM9, Good mood)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow.CurrentVoiceKey == "CAM9", "Node008 fight option did not enter Node009.");

            _speechWindow.PressLiveOption(0); // [Done] -> StartTempleDuel!
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow == null && _campaign!.TempleDuel == TempleDuelOutcome.InProgress,
                "Node009 [Done] did not start the Temple Duel.");

            // 2. Test Speech-qualified character: Speech fail -> Node002, then Speech pass -> AcceptSpeech starts departure!
            StartWithCharacter(PlayerCharacter.Neutral);
            EnsureAtElevation2();

            gate = _layout!.Objects.Single(o => o.Source.Key == _doors!.InitialTempleGateKey);
            cameron = _layout.Objects.Single(o => o.Source.Offset == CameronOffset);
            Walk(Approach(gate.Source.Header.Tile));
            UseDoor(gate.Source.Key);
            Walk(Approach(cameron.Source.Header.Tile));
            if (ArchitectureActive)
            {
                _focus = Point(cameron.Position, 0); _camera.Size = 18; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                Vector2 upperChestScreen = _camera.UnprojectPosition(Point(cameron.Position, 1.55f));
                Assert(InteractionObjectAtScreen(upperChestScreen)?.Source.Key == cameron.Source.Key,
                    "Hovering/clicking Cameron above the waist (upper chest/head height) failed to select him.");
            }
            SelectObject(cameron);

            _cameronRollOverride = () => 99; // Fail Speech check
            OpenSpeechConsultation();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _speechWindow!.PressLiveOption(0); // 108 -> Node002
            _speechWindow.PressLiveOption(0); // 117 -> Node003
            Assert(_speechWindow.LiveOptionCount == 2, "Speech-qualified Node003 should offer option 165.");
            _speechWindow.PressLiveOption(1); // 165 -> Node014 (CAM15)
            Assert(_speechWindow.CurrentVoiceKey == "CAM15", "Option 165 did not enter Node014 (CAM15).");
            _speechWindow.PressLiveOption(0); // 168 -> Node015Fail (CAM17, Bad)
            Assert(_speechWindow.CurrentVoiceKey == "CAM17" && _speechWindow.CurrentMood == CameronHeadMood.Bad,
                "Failed Speech roll did not show CAM17 and Bad mood.");
            _speechWindow.PressLiveOption(0); // 172 -> Node002
            Assert(_speechWindow.CurrentVoiceKey == "CAM2", "Option 172 did not return to Node002.");
            CloseSpeechConsultation();

            // Retry with passing Speech roll (resetting Cameron dialog first).
            _campaign!.SetCameronDialogue(null);
            _cameronRollOverride = () => 1; // Pass Speech check
            OpenSpeechConsultation();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _speechWindow!.PressLiveOption(0); // 108 -> Node002
            _speechWindow.PressLiveOption(0); // 117 -> Node003
            _speechWindow.PressLiveOption(1); // 165 -> Node014
            _speechWindow.PressLiveOption(0); // 168 -> Node015Pass (CAM16, Good)
            Assert(_speechWindow.CurrentVoiceKey == "CAM16" && _speechWindow.CurrentMood == CameronHeadMood.Good,
                "Passing Speech roll did not trigger CAM16 and Good mood.");
            _speechWindow.PressLiveOption(0); // 171 -> AcceptSpeech commits world departure!
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_speechWindow == null && _campaign.TempleProgress != null && _campaign.TempleProgress.Departure.Phase == NpcDeparturePhase.ToGate,
                "Option 171 did not commit Cameron's world Speech departure.");

            GD.Print("CAMERON_TALKING_HEAD_OK: Talking Head FRM/background/di_talk chrome, real ACM voice PCM + .lip mouth animation, low-INT, L7/L11/Node008 return, REVIEW, duel launch, and Speech pass/fail verified.");
        }
        finally
        {
            _cameronRollOverride = null;
            CloseSpeechConsultation();
            CheckpointFile.Write(CheckpointPath, CheckpointFile.Decode(baseline));
            LoadCheckpoint();
            if (hadCheckpointFile && priorCheckpointBytes != null) File.WriteAllBytes(CheckpointPath, priorCheckpointBytes);
            else if (!hadCheckpointFile && File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            if (priorSpeechFile != null) _speechCheckpointOverride = priorSpeechFile;
            if (hadFile && priorSpeechBytes != null) File.WriteAllBytes(SpeechCheckpointPath, priorSpeechBytes);
            else if (!hadFile && File.Exists(SpeechCheckpointPath)) File.Delete(SpeechCheckpointPath);
            _hud.SetInspectionVisible(priorInspection);
            _checkingNavigation = priorChecking;
        }
    }
}
