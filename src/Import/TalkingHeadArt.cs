using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FalloutRemake.Import;

public sealed record DecodedFrmFrame(int Width, int Height, int OffsetX, int OffsetY, byte[] Rgba);

public sealed record DecodedFrmAnimation(int Fps, int ActionFrame, int ShiftX, int ShiftY, DecodedFrmFrame[] Frames);

public enum HeadMood
{
    Neutral = 0,
    Good = 1,
    Bad = 2
}

public sealed record TalkingHeadAssets(
    DecodedFrmFrame Background,
    DecodedFrmAnimation NeutralMouth,
    DecodedFrmAnimation NeutralFidget1,
    DecodedFrmAnimation NeutralFidget2,
    DecodedFrmAnimation? GoodMouth,
    DecodedFrmAnimation? GoodFidget1,
    DecodedFrmAnimation? GoodFidget2,
    DecodedFrmAnimation? BadMouth,
    DecodedFrmAnimation? BadFidget1,
    DecodedFrmAnimation? BadFidget2,
    DecodedFrmAnimation? NeutralToGood,
    DecodedFrmAnimation? GoodToNeutral,
    DecodedFrmAnimation? NeutralToBad,
    DecodedFrmAnimation? BadToNeutral);

/// <summary>
/// Decodes Fallout 2 multi-frame FRM v4 animations (talking heads, backgrounds, and classic dialog chrome)
/// and resolves the optional Talking Heads mod archives alongside the base <see cref="GameData"/>.
/// </summary>
public static class TalkingHeadArt
{
    public const int FrmHeaderBytes = 62;
    public const int HeadViewportWidth = 388;
    public const int HeadViewportHeight = 200;

    public static DecodedFrmAnimation DecodeFrm(ReadOnlySpan<byte> frm, ReadOnlySpan<byte> colorPal, int direction = 0)
    {
        if (frm.Length < FrmHeaderBytes) throw new InvalidDataException("Truncated FRM header.");
        uint version = BinaryPrimitives.ReadUInt32BigEndian(frm[..4]);
        if (version != 4) throw new InvalidDataException($"Unsupported FRM version {version}.");
        if (direction is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(direction));

        int fps = BinaryPrimitives.ReadUInt16BigEndian(frm.Slice(4, 2));
        int actionFrame = BinaryPrimitives.ReadUInt16BigEndian(frm.Slice(6, 2));
        int framesPerDir = BinaryPrimitives.ReadUInt16BigEndian(frm.Slice(8, 2));
        int shiftX = BinaryPrimitives.ReadInt16BigEndian(frm.Slice(10 + direction * 2, 2));
        int shiftY = BinaryPrimitives.ReadInt16BigEndian(frm.Slice(22 + direction * 2, 2));
        int dirOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(frm.Slice(34 + direction * 4, 4)));

        int pos = FrmHeaderBytes + dirOffset;
        var frames = new DecodedFrmFrame[framesPerDir];
        for (int i = 0; i < framesPerDir; i++)
        {
            if (pos + 12 > frm.Length) throw new InvalidDataException($"Truncated FRM frame {i} header.");
            int width = BinaryPrimitives.ReadUInt16BigEndian(frm.Slice(pos, 2));
            int height = BinaryPrimitives.ReadUInt16BigEndian(frm.Slice(pos + 2, 2));
            int pixelCount = BinaryPrimitives.ReadInt32BigEndian(frm.Slice(pos + 4, 4));
            int ox = BinaryPrimitives.ReadInt16BigEndian(frm.Slice(pos + 8, 2));
            int oy = BinaryPrimitives.ReadInt16BigEndian(frm.Slice(pos + 10, 2));
            pos += 12;

            if (width <= 0 || height <= 0 || pixelCount != checked(width * height) || pos + pixelCount > frm.Length)
                throw new InvalidDataException($"Invalid FRM frame {i} geometry ({width}x{height}, bytes={pixelCount}).");

            byte[] rgba = IndexedPalette.Decode(frm.Slice(pos, pixelCount), colorPal);
            frames[i] = new DecodedFrmFrame(width, height, ox, oy, rgba);
            pos += pixelCount;
        }

        return new DecodedFrmAnimation(fps, actionFrame, shiftX, shiftY, frames);
    }

    public static DecodedFrmFrame DecodeStaticFrm(ReadOnlySpan<byte> frm, ReadOnlySpan<byte> colorPal)
    {
        DecodedFrmAnimation anim = DecodeFrm(frm, colorPal);
        if (anim.Frames.Length == 0) throw new InvalidDataException("Static FRM contains no frames.");
        return anim.Frames[0];
    }

    public static TalkingHeadAssets? LoadHead(TalkingHeadModSources sources, string headPrefix, string backgroundFrm)
    {
        if (sources.TryGetCachedHead(headPrefix, backgroundFrm, out TalkingHeadAssets? cached))
            return cached;
        if (!sources.TryReadBase("color.pal", out byte[]? palette) || palette == null) return null;
        if (!sources.TryReadAny(backgroundFrm, out byte[]? bgRaw) || bgRaw == null) return null;

        DecodedFrmAnimation? Optional(string suffix) =>
            sources.TryReadAny($"art/heads/{headPrefix}{suffix}.frm", out byte[]? raw) && raw != null
                ? DecodeFrm(raw, palette)
                : null;

        DecodedFrmAnimation? np = Optional("np");
        DecodedFrmAnimation? nf1 = Optional("nf1");
        DecodedFrmAnimation? nf2 = Optional("nf2");
        if (np == null || nf1 == null || nf2 == null)
        {
            sources.CacheHead(headPrefix, backgroundFrm, null);
            return null;
        }

        var assets = new TalkingHeadAssets(
            DecodeStaticFrm(bgRaw, palette),
            np, nf1, nf2,
            Optional("gp"), Optional("gf1"), Optional("gf2"),
            Optional("bp"), Optional("bf1"), Optional("bf2"),
            Optional("ng"), Optional("gn"),
            Optional("nb"), Optional("bn"));
        sources.CacheHead(headPrefix, backgroundFrm, assets);
        return assets;
    }
}

/// <summary>
/// Resolves Cameron talking-head FRMs, voice ACM/.lip pairs, and Talking Heads <c>.msg</c>
/// files from the game's <c>mods/</c> directory or local reference mod installation, while
/// delegating base game files (<c>color.pal</c>, <c>art/backgrnd/*</c>, <c>art/intrface/*</c>)
/// to the configured <see cref="GameData"/> instance.
/// </summary>
public sealed class TalkingHeadModSources
{
    private static readonly string[] DefaultFallbackModDirs =
    {
        @"C:\Dev\FalloutReference\Fallout2RestorationProject\fallout2\Fallout 2 English\mods"
    };

    private static readonly string[] ModArchiveOrder =
    {
        "talking_heads_that_rpu_map_update_patch.dat",
        "talking_heads_audio.dat",
        "talking_heads.dat"
    };

    private readonly GameData _baseData;
    private readonly List<DatArchive> _modArchives;
    private readonly Dictionary<string, TalkingHeadAssets?> _headCache = new(StringComparer.OrdinalIgnoreCase);

    internal bool TryGetCachedHead(string headPrefix, string backgroundFrm, out TalkingHeadAssets? assets) =>
        _headCache.TryGetValue($"{headPrefix}|{backgroundFrm}", out assets);

    internal void CacheHead(string headPrefix, string backgroundFrm, TalkingHeadAssets? assets) =>
        _headCache[$"{headPrefix}|{backgroundFrm}"] = assets;

    public TalkingHeadModSources(GameData baseData, IEnumerable<string>? extraModDirectories = null)
    {
        _baseData = baseData ?? throw new ArgumentNullException(nameof(baseData));
        var candidates = new List<string>();
        string primaryMods = Path.Combine(baseData.Root, "mods");
        if (Directory.Exists(primaryMods)) candidates.Add(primaryMods);
        if (extraModDirectories != null)
            foreach (string dir in extraModDirectories)
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) candidates.Add(dir);

        string? envDir = Environment.GetEnvironmentVariable("FALLOUT2_TALKING_HEADS_DIR");
        if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir)) candidates.Add(envDir);

        foreach (string fallback in DefaultFallbackModDirs)
            if (Directory.Exists(fallback)) candidates.Add(fallback);

        _modArchives = new List<DatArchive>();
        var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string modName in ModArchiveOrder)
        {
            foreach (string dir in candidates)
            {
                string full = Path.GetFullPath(Path.Combine(dir, modName));
                if (File.Exists(full) && loadedPaths.Add(full))
                {
                    _modArchives.Add(new DatArchive(full));
                    break;
                }
            }
        }
    }

    public bool HasTalkingHeads => _modArchives.Count > 0;

    public bool TryReadBase(string virtualPath, out byte[]? bytes)
    {
        try
        {
            bytes = _baseData.Read(virtualPath).Bytes;
            return true;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        {
            bytes = null;
            return false;
        }
    }

    public bool TryReadMod(string virtualPath, out byte[]? bytes)
    {
        string normalized = DatArchive.NormalizePath(virtualPath);
        foreach (DatArchive archive in _modArchives)
        {
            if (archive.Entries.ContainsKey(normalized))
            {
                bytes = archive.Read(normalized);
                return true;
            }
        }
        bytes = null;
        return false;
    }

    public bool TryReadMessageText(string language, string fileName, out MessageTextFile? messages)
    {
        string normalizedLang = string.IsNullOrWhiteSpace(language) ? "english" : language.Trim().ToLowerInvariant();
        string path = $"text/{normalizedLang}/dialog/{fileName}";
        if (TryReadMod(path, out byte[]? modBytes) && modBytes != null)
        {
            messages = MessageTextFile.Read(new GameResource(path, "talking_heads", modBytes));
            return true;
        }
        if (!string.Equals(normalizedLang, "english", StringComparison.Ordinal))
        {
            string fallback = $"text/english/dialog/{fileName}";
            if (TryReadMod(fallback, out byte[]? enBytes) && enBytes != null)
            {
                messages = MessageTextFile.Read(new GameResource(fallback, "talking_heads", enBytes));
                return true;
            }
        }
        if (TryReadBase(path, out byte[]? baseBytes) && baseBytes != null)
        {
            messages = MessageTextFile.Read(new GameResource(path, "base", baseBytes));
            return true;
        }
        messages = null;
        return false;
    }

    public bool TryReadAny(string virtualPath, out byte[]? bytes) =>
        TryReadMod(virtualPath, out bytes) || TryReadBase(virtualPath, out bytes);

    public bool TryReadSpeechAudio(string voiceKey, out DecodedAudio? audio, out LipSyncData? lip) =>
        TryReadSpeechAudio("cam", voiceKey, out audio, out lip);

    public bool TryReadSpeechAudio(string speechFolder, string voiceKey, out DecodedAudio? audio, out LipSyncData? lip)
    {
        audio = null;
        lip = null;
        if (string.IsNullOrWhiteSpace(speechFolder) || string.IsNullOrWhiteSpace(voiceKey)) return false;

        string folder = speechFolder.Trim().Trim('/').ToLowerInvariant();
        string key = voiceKey.Trim().ToLowerInvariant();
        string acmPath = $"sound/speech/{folder}/{key}.acm";
        if (!TryReadAny(acmPath, out byte[]? acmBytes) || acmBytes == null)
            return false;

        audio = AcmDecoder.Decode(acmBytes, forceMono: true);

        string lipPath = $"sound/speech/{folder}/{key}.lip";
        if (TryReadAny(lipPath, out byte[]? lipBytes) && lipBytes != null)
            lip = LipSyncData.Decode(lipBytes);

        return true;
    }
}
