using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Pool of <see cref="AudioStreamPlayer"/>s decoding classic Fallout 2 <c>sound/sfx/*.acm</c> files on demand
/// via <see cref="AcmDecoder"/>. Safe in <c>--headless</c> mode and caches decoded <see cref="AudioStreamWav"/>s.
/// </summary>
public partial class GameAudioPlayer : Node
{
    private const int PoolSize = 8;
    private const int MaxRecentLog = 64;

    private readonly List<AudioStreamPlayer> _players = new(PoolSize);
    private readonly Dictionary<string, AudioStreamWav?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Path, ulong TickMs)> _recentSfx = new();
    private GameData? _data;
    private HashSet<string>? _availableSfx;
    private int _nextIndex;

    public IReadOnlyList<(string Path, ulong TickMs)> RecentSfx => _recentSfx;

    public override void _Ready()
    {
        for (int i = 0; i < PoolSize; i++)
        {
            var player = new AudioStreamPlayer { Name = $"SfxChannel{i}", Bus = "Master" };
            _players.Add(player);
            AddChild(player);
        }
    }

    public void ConfigureData(string? directory)
    {
        _cache.Clear();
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
        _cache.Clear();
    }

    private void RecordSfx(string normalized)
    {
        _recentSfx.Add((normalized, Time.GetTicksMsec()));
        while (_recentSfx.Count > MaxRecentLog) _recentSfx.RemoveAt(0);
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
