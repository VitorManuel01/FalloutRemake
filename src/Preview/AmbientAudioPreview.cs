using System;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Connects Fallout 2 classic ACM ambient music (<c>17arroyo.acm</c>, <c>13carvrn.acm</c>, <c>03wrldmp.acm</c>),
/// weighted <c>ambient_sfx</c> from <c>data/maps.txt</c>, animation-phase-synced terrain footsteps and UI clicks to
/// <see cref="GameAudioPlayer"/> without mutating domain/checkpoint state.
/// </summary>
public partial class TemplePreview
{
    private bool _ambientAudioEnabled = true;
    private int _footstepCounter;
    private string _lastFootstepClip = "";
    private double _lastFootstepAnimPos = -1.0;
    private double _footstepCooldown;
    private float _fallbackFootstepDist;
    private Vector3 _lastFootstepWorldPos;

    private bool AmbientAudioOn => _ambientAudioEnabled;

    private void SetAmbientAudioEnabled(bool enabled)
    {
        _ambientAudioEnabled = enabled;
        _sfxPlayer.SetAmbientAudioEnabled(enabled);
        if (enabled && _campaign != null) SyncMapAmbientAudio(_campaign.CurrentMap);
    }

    private void SyncMapAmbientAudio(int mapId)
    {
        string track = AmbientAudioCatalog.MusicTrackForMap(mapId, _mapCatalog);
        var pool = AmbientAudioCatalog.AmbientPoolForMap(mapId, _mapCatalog);
        _sfxPlayer.ConfigureAmbient(pool);
        // Automated regression suites (other than explicit audio checks) skip decoding multi-MB music tracks
        // on startup so existing headless tests stay fast and isolated.
        if (_test && !_prl04Test && !_prl05Test) return;
        if (!_ambientAudioEnabled) return;
        if (!_sfxPlayer.PlayMusic(track) && track != AmbientAudioCatalog.DesertWindFallback)
            _sfxPlayer.PlayMusic(AmbientAudioCatalog.DesertWindFallback);
    }

    private void PlayWorldMapAmbientMusic()
    {
        _sfxPlayer.ConfigureAmbient(Array.Empty<MapAmbientSfx>());
        if (!_ambientAudioEnabled) return;
        if (!_sfxPlayer.PlayMusic(AmbientAudioCatalog.WorldMapMusic))
            _sfxPlayer.PlayMusic(AmbientAudioCatalog.DesertWindFallback);
    }

    // Exact FO4 animation FootLeft / FootRight plant timestamps (seconds) from human_unarmed/Human_FO4_Anims animlibs.
    private static bool TryGetFootPlantTimes(string clip, out double leftSec, out double rightSec)
    {
        switch (clip)
        {
            case "RunForward":
            case "Unarmed_Run":
                leftSec = 0.067; rightSec = 0.400; return true;
            case "Walk_Sneak":
                leftSec = 0.667; rightSec = 1.767; return true;
            case "Walk_Unarmed":
            case "WalkForward":
            case "Walk_Spear":
            case "Walk_Spear_L":
                leftSec = 0.433; rightSec = 1.033; return true;
            default:
                leftSec = rightSec = -1.0; return false;
        }
    }

    private static bool CrossedLoopTimestamp(double prev, double curr, double marker, double length)
    {
        if (prev < 0.0 || marker < 0.0 || length <= 0.05) return false;
        if (curr >= prev) return prev < marker && curr >= marker;
        // Looped back around clip end -> 0
        return (prev < marker && marker <= length) || (0.0 <= marker && curr >= marker);
    }

    private void AdvanceAmbientAudio(double delta)
    {
        if (!_ambientAudioEnabled || _test) return;
        _sfxPlayer.TickAmbient(delta);
        if (_footstepCooldown > 0.0) _footstepCooldown = Math.Max(0.0, _footstepCooldown - delta);

        bool walkerMoving = _walker != null && _walker.Moving && _campaign != null;
        bool rigMoving = _playerRig is { Moving: > 0f } && _campaign != null;
        if (!walkerMoving && !rigMoving)
        {
            _lastFootstepClip = "";
            _lastFootstepAnimPos = -1.0;
            _fallbackFootstepDist = 0f;
            if (_walkerNode != null && IsInstanceValid(_walkerNode))
                _lastFootstepWorldPos = _walkerNode.Position;
            return;
        }

        bool sneaking = _campaign?.Sneaking == true && !InCombat && !PlayerInCombatStance;
        AnimationPlayer? player = _playerRig?.Player;
        if (player != null && IsInstanceValid(player) && player.IsPlaying())
        {
            string clip = player.CurrentAnimation.ToString();
            if (TryGetFootPlantTimes(clip, out double leftSec, out double rightSec))
            {
                double curr = player.CurrentAnimationPosition;
                double len = player.CurrentAnimationLength;
                if (clip != _lastFootstepClip)
                {
                    _lastFootstepClip = clip;
                    _lastFootstepAnimPos = curr;
                }
                else
                {
                    bool crossed = CrossedLoopTimestamp(_lastFootstepAnimPos, curr, leftSec, len)
                        || CrossedLoopTimestamp(_lastFootstepAnimPos, curr, rightSec, len);
                    _lastFootstepAnimPos = curr;
                    if (crossed && _footstepCooldown <= 0.0)
                    {
                        bool running = clip is "RunForward" or "Unarmed_Run";
                        PlayTerrainFootstep(_campaign!.CurrentMap, running: running, sneaking: sneaking);
                        _footstepCooldown = running ? 0.14 : 0.18;
                    }
                }
                return;
            }
        }

        // Fallback when playing without an animated 3D human rig (e.g. provisional capsule mode): stride-distance steps.
        if (_walkerNode != null && IsInstanceValid(_walkerNode))
        {
            Vector3 curPos = _walkerNode.Position;
            float dist = new Vector2(curPos.X - _lastFootstepWorldPos.X, curPos.Z - _lastFootstepWorldPos.Z).Length();
            _lastFootstepWorldPos = curPos;
            if (dist < 4.0f)
            {
                _fallbackFootstepDist += dist;
                float stepStride = PlayerRunning ? 1.25f : sneaking ? 0.58f : 0.70f;
                if (_fallbackFootstepDist >= stepStride && _footstepCooldown <= 0.0)
                {
                    _fallbackFootstepDist -= stepStride;
                    PlayTerrainFootstep(_campaign!.CurrentMap, running: PlayerRunning, sneaking: sneaking);
                    _footstepCooldown = 0.16;
                }
            }
        }
    }

    private void PlayTerrainFootstep(int mapId, bool onBridgeDeck = false, bool running = false, bool sneaking = false)
    {
        if (!_ambientAudioEnabled) return;
        TerrainAudioSurface surface = ResolveFootstepSurface(mapId, onBridgeDeck);
        var (path, pitch, vol) = AmbientAudioCatalog.Footstep(surface, _footstepCounter++, _sfxPlayer.HasSfx, running, sneaking);
        if (path != null) _sfxPlayer.PlaySfx(path, vol, pitch);
    }

    private TerrainAudioSurface ResolveFootstepSurface(int mapId, bool forceBridgeDeck)
    {
        if (forceBridgeDeck || IsOnArroyoBridgeDeck()) return TerrainAudioSurface.WoodBridge;
        if (mapId == 4 && _walker != null)
        {
            int col = _walker.CurrentHex % 200;
            int row = _walker.CurrentHex / 200;
            // Hakunin's tilled garden / wet loam patch in NW Arroyo Village
            if (row is >= 45 and <= 75 && col is >= 70 and <= 105)
                return TerrainAudioSurface.Grass;
        }
        return AmbientAudioCatalog.SurfaceForMap(mapId, false);
    }

    private void PlayUiClickSfx(string path = AmbientAudioCatalog.UiButtonPress, float volumeDb = -6.0f)
    {
        if (!_sfxPlayer.HasSfx(path)) return;
        _sfxPlayer.PlaySfx(path, volumeDb);
    }

    private bool IsOnArroyoBridgeDeck()
    {
        if (_campaign?.CurrentMap != 5 || _walker == null) return false;
        int col = _walker.CurrentHex % 200;
        int row = _walker.CurrentHex / 200;
        // Exact Arroyo Great Bridge deck span over the central chasm (rows 92..124, cols 88..112).
        return row is >= 92 and <= 124 && col is >= 88 and <= 112;
    }
}
