using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Pool of <see cref="AudioStreamPlayer"/>s decoding classic Fallout 2 <c>sound/sfx/*.acm</c> and
/// <c>sound/music/*.acm</c> files on demand via <see cref="AcmDecoder"/>. Safe in <c>--headless</c> mode,
/// caches decoded <see cref="AudioStreamWav"/>s, loops map ambient music, and schedules weighted ambient SFX.
/// </summary>
public partial class GameAudioPlayer : Node
{
    private const int PoolSize = 8;
    private const int MaxRecentLog = 64;
    private const double AmbientMinIntervalSec = 11.0;
    private const double AmbientMaxIntervalSec = 24.0;

    private readonly List<AudioStreamPlayer> _players = new(PoolSize);
    private readonly Dictionary<string, AudioStreamWav?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (AudioStreamWav? Stream, int Samples, int SampleRate)> _musicCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Path, ulong TickMs)> _recentSfx = new();
    private readonly List<(string Track, ulong TickMs)> _recentMusic = new();
    private readonly List<(string Path, ulong TickMs)> _recentAmbient = new();
    private readonly Random _ambientRng = new(0x4152524F); // deterministic seed ("ARRO")
    private AudioStreamPlayer? _musicPlayer;
    private AudioStreamPlayer? _ambientSfxPlayer;
    private IReadOnlyList<MapAmbientSfx> _ambientPool = Array.Empty<MapAmbientSfx>();
    private double _ambientCountdown = AmbientMinIntervalSec;
    private GameData? _data;
    private HashSet<string>? _availableSfx;
    private int _nextIndex;

    public IReadOnlyList<(string Path, ulong TickMs)> RecentSfx => _recentSfx;
    public IReadOnlyList<(string Track, ulong TickMs)> RecentMusic => _recentMusic;
    public IReadOnlyList<(string Path, ulong TickMs)> RecentAmbient => _recentAmbient;
    public string? CurrentMusicTrack { get; private set; }
    public int LastMusicSampleCount { get; private set; }
    public int LastMusicSampleRate { get; private set; }
    public bool MusicEnabled { get; private set; } = true;
    public bool AmbientEnabled { get; private set; } = true;
    public bool IsMusicPlaying => _musicPlayer?.Playing == true;

    public override void _Ready()
    {
        for (int i = 0; i < PoolSize; i++)
        {
            var player = new AudioStreamPlayer { Name = $"SfxChannel{i}", Bus = "Master" };
            _players.Add(player);
            AddChild(player);
        }
        _musicPlayer = new AudioStreamPlayer { Name = "AmbientMusicChannel", Bus = "Master", VolumeDb = -9.0f };
        AddChild(_musicPlayer);
        _ambientSfxPlayer = new AudioStreamPlayer { Name = "AmbientSfxChannel", Bus = "Master", VolumeDb = -10.0f };
        AddChild(_ambientSfxPlayer);
    }

    public void ConfigureData(string? directory)
    {
        StopMusic();
        _cache.Clear();
        _musicCache.Clear();
        _availableSfx = null;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            _data = null;
            return;
        }
        try
        {
            _data = new GameData(directory);
            _availableSfx = _data.FindPaths("sound/sfx/").ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _data = null;
            _availableSfx = null;
            GD.Print("SFX_DATA_UNAVAILABLE: " + error.Message);
        }
    }

    public bool HasMusic(string? trackNameOrPath) => _data != null && _data.HasMusic(trackNameOrPath);

    public void SetAmbientAudioEnabled(bool enabled)
    {
        MusicEnabled = enabled;
        AmbientEnabled = enabled;
        if (!enabled)
        {
            _musicPlayer?.Stop();
            _ambientSfxPlayer?.Stop();
        }
        else if (!string.IsNullOrWhiteSpace(CurrentMusicTrack))
        {
            string resume = CurrentMusicTrack;
            CurrentMusicTrack = null;
            PlayMusic(resume);
        }
    }

    /// <summary>
    /// Decodes (once) and loops a classic Fallout 2 ACM music track (<c>sound/music/&lt;track&gt;.acm</c>).
    /// Keeps <see cref="RecentSfx"/> untouched so combat/UI SFX assertions stay isolated.
    /// </summary>
    public bool PlayMusic(string? trackNameOrPath, float volumeDb = -9.0f)
    {
        if (string.IsNullOrWhiteSpace(trackNameOrPath) || _data == null) return false;
        string normalized;
        try { normalized = GameData.NormalizeMusicPath(trackNameOrPath); }
        catch (InvalidDataException) { return false; }

        if (string.Equals(CurrentMusicTrack, normalized, StringComparison.OrdinalIgnoreCase) && (_musicPlayer?.Playing == true || !MusicEnabled))
            return true;

        if (!_musicCache.TryGetValue(normalized, out var cached))
        {
            cached = LoadMusicWav(normalized);
            _musicCache[normalized] = cached;
        }
        if (cached.Stream == null) return false;

        CurrentMusicTrack = normalized;
        LastMusicSampleCount = cached.Samples;
        LastMusicSampleRate = cached.SampleRate;
        RecordMusic(normalized);

        if (_musicPlayer == null) return true;
        _musicPlayer.Stop();
        _musicPlayer.Stream = cached.Stream;
        _musicPlayer.VolumeDb = volumeDb;
        if (MusicEnabled) _musicPlayer.Play();
        return true;
    }

    public void StopMusic()
    {
        CurrentMusicTrack = null;
        if (_musicPlayer != null)
        {
            _musicPlayer.Stop();
            _musicPlayer.Stream = null;
        }
    }

    /// <summary>Configures the weighted random ambient SFX pool (from <c>data/maps.txt</c> <c>ambient_sfx</c>).</summary>
    public void ConfigureAmbient(IReadOnlyList<MapAmbientSfx>? pool)
    {
        _ambientPool = pool ?? Array.Empty<MapAmbientSfx>();
        _ambientCountdown = AmbientMinIntervalSec + _ambientRng.NextDouble() * (AmbientMaxIntervalSec - AmbientMinIntervalSec) * 0.5;
    }

    /// <summary>Advances the ambient SFX timer and triggers a weighted <c>sound/sfx/*.acm</c> when due.</summary>
    public string? TickAmbient(double delta)
    {
        if (!AmbientEnabled || _data == null || _ambientPool.Count == 0 || delta <= 0) return null;
        _ambientCountdown -= delta;
        if (_ambientCountdown > 0) return null;
        _ambientCountdown = AmbientMinIntervalSec + _ambientRng.NextDouble() * (AmbientMaxIntervalSec - AmbientMinIntervalSec);
        return TriggerAmbientSfxNow(_ambientRng.NextDouble());
    }

    /// <summary>Immediately picks and plays one weighted ambient SFX from the configured pool (useful for deterministic verification).</summary>
    public string? TriggerAmbientSfxNow(double roll01 = 0.0, float volumeDb = -10.5f)
    {
        if (!AmbientEnabled || _data == null || _ambientPool.Count == 0) return null;
        string? picked = AmbientAudioCatalog.PickAmbientSfx(_ambientPool, roll01, HasSfx);
        if (picked == null) return null;
        if (!_cache.TryGetValue(picked, out AudioStreamWav? stream))
        {
            stream = LoadWav(picked);
            _cache[picked] = stream;
        }
        if (stream == null) return null;
        RecordAmbient(picked);
        if (_ambientSfxPlayer != null)
        {
            _ambientSfxPlayer.Stop();
            _ambientSfxPlayer.Stream = stream;
            _ambientSfxPlayer.VolumeDb = volumeDb;
            _ambientSfxPlayer.PitchScale = 1.0f;
            _ambientSfxPlayer.Play();
        }
        return picked;
    }

    public bool HasSfx(string? virtualPath)
    {
        if (string.IsNullOrWhiteSpace(virtualPath) || _data == null) return false;
        string normalized = DatArchive.NormalizePath(virtualPath);
        if (_availableSfx != null) return _availableSfx.Contains(normalized);
        return true;
    }

    public void ClearRecent() => _recentSfx.Clear();

    public bool PlaySfx(string? virtualPath, float volumeDb = 0f, float pitchScale = 1f)
    {
        if (string.IsNullOrWhiteSpace(virtualPath)) return false;
        string normalized;
        AudioStreamWav? stream;
        if (virtualPath.StartsWith("res://", StringComparison.Ordinal))
        {
            // Project sounds (the Fallout 4 combat set): imported WAVs, no game data needed.
            normalized = virtualPath;
            if (!_cache.TryGetValue(normalized, out stream))
                _cache[normalized] = stream = ResourceLoader.Exists(normalized) ? ResourceLoader.Load<AudioStreamWav>(normalized) : null;
        }
        else
        {
            if (_data == null) return false;
            try { normalized = DatArchive.NormalizePath(virtualPath); }
            catch (InvalidDataException) { return false; }
            if (!_cache.TryGetValue(normalized, out stream))
            {
                stream = LoadWav(normalized);
                _cache[normalized] = stream;
            }
        }
        if (stream == null) return false;

        RecordSfx(normalized);
        if (_players.Count == 0) return true;

        AudioStreamPlayer? slot = _players.FirstOrDefault(p => !p.Playing);
        if (slot == null)
        {
            slot = _players[_nextIndex % _players.Count];
            _nextIndex++;
            slot.Stop();
        }
        slot.Stream = stream;
        slot.VolumeDb = volumeDb;
        slot.PitchScale = Mathf.Clamp(pitchScale, 0.5f, 2.0f);
        slot.Play();
        return true;
    }

    public override void _ExitTree()
    {
        foreach (AudioStreamPlayer player in _players)
        {
            player.Stop();
            player.Stream = null;
        }
        _players.Clear();
        if (_musicPlayer != null) { _musicPlayer.Stop(); _musicPlayer.Stream = null; }
        if (_ambientSfxPlayer != null) { _ambientSfxPlayer.Stop(); _ambientSfxPlayer.Stream = null; }
        _cache.Clear();
        _musicCache.Clear();
        CurrentMusicTrack = null;
    }

    private void RecordSfx(string normalized)
    {
        _recentSfx.Add((normalized, Time.GetTicksMsec()));
        while (_recentSfx.Count > MaxRecentLog) _recentSfx.RemoveAt(0);
    }

    private void RecordMusic(string normalized)
    {
        _recentMusic.Add((normalized, Time.GetTicksMsec()));
        while (_recentMusic.Count > MaxRecentLog) _recentMusic.RemoveAt(0);
    }

    private void RecordAmbient(string normalized)
    {
        _recentAmbient.Add((normalized, Time.GetTicksMsec()));
        while (_recentAmbient.Count > MaxRecentLog) _recentAmbient.RemoveAt(0);
    }

    private (AudioStreamWav? Stream, int Samples, int SampleRate) LoadMusicWav(string normalized)
    {
        if (_data == null) return (null, 0, 0);
        try
        {
            byte[] raw = _data.ReadMusic(normalized).Bytes;
            DecodedAudio decoded = AcmDecoder.Decode(raw, forceMono: false);
            int channels = Math.Max(1, decoded.Channels);
            int frameCount = decoded.TotalSamples / channels;
            var stream = new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = decoded.SampleRate,
                Stereo = channels > 1,
                LoopMode = AudioStreamWav.LoopModeEnum.Forward,
                LoopBegin = 0,
                LoopEnd = frameCount,
                Data = decoded.Pcm16LittleEndian
            };
            return (stream, decoded.TotalSamples, decoded.SampleRate);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or InvalidDataException or IOException)
        {
            GD.Print($"MUSIC_LOAD_SKIPPED ({normalized}): {error.Message}");
            return (null, 0, 0);
        }
    }

    private AudioStreamWav? LoadWav(string normalized)
    {
        if (_data == null || (_availableSfx != null && !_availableSfx.Contains(normalized))) return null;
        try
        {
            byte[] raw = _data.Read(normalized).Bytes;
            DecodedAudio decoded = AcmDecoder.Decode(raw, forceMono: false);
            return new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = decoded.SampleRate,
                Stereo = decoded.Channels > 1,
                Data = decoded.Pcm16LittleEndian
            };
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or InvalidDataException or IOException)
        {
            GD.Print($"SFX_LOAD_SKIPPED ({normalized}): {error.Message}");
            return null;
        }
    }
}
