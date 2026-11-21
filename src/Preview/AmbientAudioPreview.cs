using System;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Connects Fallout 2 classic ACM ambient music (<c>17arroyo.acm</c>, <c>13carvrn.acm</c>, <c>03wrldmp.acm</c>),
/// weighted <c>ambient_sfx</c> from <c>data/maps.txt</c>, outdoor terrain footsteps and UI clicks to
/// <see cref="GameAudioPlayer"/> without mutating domain/checkpoint state.
/// </summary>
public partial class TemplePreview
{
    private bool _ambientAudioEnabled = true;
    private int _footstepCounter;
    private int _lastFootstepHex = -1;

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

    private void AdvanceAmbientAudio(double delta)
    {
        if (!_ambientAudioEnabled || _test) return;
        _sfxPlayer.TickAmbient(delta);
        if (_walker != null && _walker.Moving && _campaign != null)
        {
            int hex = _walker.CurrentHex;
            if (hex != _lastFootstepHex)
            {
                _lastFootstepHex = hex;
                PlayTerrainFootstep(_campaign.CurrentMap);
            }
        }
        else if (_walker != null)
        {
            _lastFootstepHex = _walker.CurrentHex;
        }
    }

    private void PlayTerrainFootstep(int mapId, bool onBridgeDeck = false)
    {
        if (!_ambientAudioEnabled) return;
        TerrainAudioSurface surface = AmbientAudioCatalog.SurfaceForMap(mapId, onBridgeDeck || IsOnArroyoBridgeDeck());
        var (path, pitch, vol) = AmbientAudioCatalog.Footstep(surface, _footstepCounter++, _sfxPlayer.HasSfx);
        if (path != null) _sfxPlayer.PlaySfx(path, vol, pitch);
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
        // Arroyo Great Bridge span crosses the central chasm roughly around rows 85..135, cols 80..120.
        return row is >= 85 and <= 135 && col is >= 80 and <= 120;
    }
}
