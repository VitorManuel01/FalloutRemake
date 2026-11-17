using System;
using System.Buffers.Binary;
using System.IO;

namespace FalloutRemake.Import;

public readonly record struct LipMarker(int Type, int Position);

/// <summary>
/// Parses Fallout 2 binary <c>.lip</c> lip-sync tracks (big-endian 44-byte header,
/// phoneme sequence <c>0..41</c>, and PCM byte-offset markers) and maps elapsed playback
/// time onto the 9 talking-head mouth frames (<c>0..8</c>).
/// </summary>
public sealed class LipSyncData
{
    public const int HeaderBytes = 44;

    // Official Fallout 2 phoneme-to-mouth-shape lookup table (`speech.cpp`).
    private static readonly int[] PhonemeToFrame =
    {
        0, 3, 1, 1, 3, 1, 1, 1, 7, 8, 7, 3, 1, 8,
        1, 7, 7, 6, 6, 2, 2, 2, 2, 4, 4, 5, 5, 2,
        2, 2, 2, 2, 6, 2, 2, 5, 8, 2, 2, 2, 2, 8
    };

    public int Version { get; }
    public int AcmSize { get; }
    public byte[] Phonemes { get; }
    public LipMarker[] Markers { get; }

    private LipSyncData(int version, int acmSize, byte[] phonemes, LipMarker[] markers)
    {
        Version = version;
        AcmSize = acmSize;
        Phonemes = phonemes;
        Markers = markers;
    }

    public static LipSyncData Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderBytes) throw new InvalidDataException("Truncated .lip header.");

        int version = BinaryPrimitives.ReadInt32BigEndian(data.Slice(0, 4));
        int acmSize = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
        int phonemeCount = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
        int markerCount = BinaryPrimitives.ReadInt32BigEndian(data.Slice(28, 4));

        if (version != 2 || acmSize < 0 || phonemeCount < 0 || markerCount < 0)
            throw new InvalidDataException($"Invalid .lip header (version={version}, acmSize={acmSize}, phonemes={phonemeCount}, markers={markerCount}).");

        int expectedSize = checked(HeaderBytes + phonemeCount + markerCount * 8);
        if (data.Length < expectedSize)
            throw new InvalidDataException($"Truncated .lip payload ({data.Length} < {expectedSize}).");

        byte[] phonemes = data.Slice(HeaderBytes, phonemeCount).ToArray();
        var markers = new LipMarker[markerCount];
        int markerOffset = HeaderBytes + phonemeCount;
        for (int i = 0; i < markerCount; i++)
        {
            int pos = markerOffset + i * 8;
            markers[i] = new LipMarker(
                BinaryPrimitives.ReadInt32BigEndian(data.Slice(pos, 4)),
                BinaryPrimitives.ReadInt32BigEndian(data.Slice(pos + 4, 4)));
        }

        return new LipSyncData(version, acmSize, phonemes, markers);
    }

    public static int MouthFrameForPhoneme(int phoneme) =>
        (uint)phoneme < (uint)PhonemeToFrame.Length ? PhonemeToFrame[phoneme] : 0;

    public int PhonemeAtBytePosition(int bytePosition)
    {
        if (Phonemes.Length == 0 || Markers.Length == 0) return 0;

        int activeIndex = 0;
        int limit = Math.Min(Phonemes.Length, Markers.Length);
        for (int i = 1; i < limit; i++)
        {
            if (Markers[i].Position <= bytePosition)
                activeIndex = i;
            else
                break;
        }
        return Phonemes[activeIndex];
    }

    public int MouthFrameAtSeconds(double seconds, int sampleRate = 22050, int channels = 1)
    {
        if (seconds < 0 || sampleRate <= 0 || channels <= 0 || AcmSize <= 0) return 0;
        long bytePos = (long)(seconds * sampleRate * channels * 2);
        if (bytePos >= AcmSize) return 0;
        return MouthFrameForPhoneme(PhonemeAtBytePosition((int)bytePos));
    }
}
