using System;
using System.Buffers.Binary;
using System.IO;

namespace FalloutRemake.Import;

public sealed record DecodedAudio(int SampleRate, int Channels, int TotalSamples, byte[] Pcm16LittleEndian)
{
    public double DurationSeconds => SampleRate > 0 && Channels > 0
        ? (double)TotalSamples / (SampleRate * Channels)
        : 0.0;
}

/// <summary>
/// Decodes Interplay ACM compressed audio streams into 16-bit signed little-endian PCM.
/// Fallout 2 speech and SFX streams store interleaved mono sample count in the ACM header
/// with <c>channels = 2</c>; pass <paramref name="forceMono"/> = <see langword="true"/>
/// for speech playback matching .lip byte positions (<c>TotalSamples * 2</c>).
/// </summary>
public static class AcmDecoder
{
    public const uint AcmSignature = 0x01032897u;

    private static readonly sbyte[] Mul3Table = BuildMul3Table();
    private static readonly sbyte[] Mul5Table = BuildMul5Table();
    private static readonly sbyte[] Mul11Table = BuildMul11Table();
    private static readonly sbyte[] K2Values = { -2, -1, 1, 2 };
    private static readonly sbyte[] K3HighValues = { -3, -2, 2, 3 };
    private static readonly sbyte[] K4Values = { -4, -3, -2, -1, 1, 2, 3, 4 };

    public static DecodedAudio Decode(ReadOnlySpan<byte> data, bool forceMono = true)
    {
        if (data.Length < 14) throw new InvalidDataException("Truncated ACM audio header.");
        uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data[..4]);
        if (signature != AcmSignature) throw new InvalidDataException($"Invalid ACM signature 0x{signature:X8}.");

        int totalSamples = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4, 4));
        int headerChannels = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
        int sampleRate = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(10, 2));
        ushort packAttr = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(12, 2));
        int levels = packAttr & 0x0F;
        int rows = packAttr >> 4;

        if (totalSamples < 0 || headerChannels < 1 || sampleRate <= 0 || levels > 12 || (totalSamples > 0 && rows <= 0))
            throw new InvalidDataException($"Unsupported ACM parameters (samples={totalSamples}, ch={headerChannels}, rate={sampleRate}, levels={levels}, rows={rows}).");

        int outChannels = forceMono ? 1 : headerChannels;
        if (totalSamples == 0) return new DecodedAudio(sampleRate, outChannels, 0, Array.Empty<byte>());

        int cols = 1 << levels;
        int blockSize = cols * rows;
        var block = new int[blockSize];
        var wrap = new int[2 * levels];
        byte[] pcm = new byte[checked(totalSamples * 2)];

        var bits = new BitReader(data[14..]);
        int writtenSamples = 0;

        while (writtenSamples < totalSamples)
        {
            _ = bits.Read(4); // Amplitude table power (entries scale linearly by `val`).
            short val = unchecked((short)bits.Read(16));
            Array.Clear(block);

            for (int col = 0; col < cols; col++)
                DecodeColumn(ref bits, block, col, cols, rows, val);

            if (levels > 0)
                SubbandSynthesis(wrap, block, levels, rows, cols);

            int toCopy = Math.Min(blockSize, totalSamples - writtenSamples);
            for (int i = 0; i < toCopy; i++)
            {
                short sample = (short)Math.Clamp(block[i] >> levels, short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan((writtenSamples + i) * 2, 2), sample);
            }
            writtenSamples += toCopy;
        }

        return new DecodedAudio(sampleRate, outChannels, totalSamples, pcm);
    }

    private static void DecodeColumn(ref BitReader bits, int[] block, int col, int cols, int rows, short val)
    {
        int ind = bits.Read(5);
        if (ind == 0) return;

        if (ind is >= 3 and <= 16)
        {
            int half = 1 << (ind - 1);
            for (int r = 0; r < rows; r++)
                block[r * cols + col] = (bits.Read(ind) - half) * val;
            return;
        }

        switch (ind)
        {
            case 17:
            case 18:
            case 20:
            case 21:
            case 23:
            case 24:
            case 26:
            case 27:
                FillRunLength(ref bits, block, col, cols, rows, val, ind);
                return;
            case 19:
                FillPackedTriples(ref bits, block, col, cols, rows, val, 5, 27, Mul3Table);
                return;
            case 22:
                FillPackedTriples(ref bits, block, col, cols, rows, val, 7, 125, Mul5Table);
                return;
            case 29:
                for (int r = 0; r < rows; r += 2)
                {
                    int v = bits.Read(7);
                    if (v >= 121) throw new InvalidDataException($"Invalid t3_7 code {v}.");
                    int baseIdx = v * 2;
                    block[r * cols + col] = Mul11Table[baseIdx] * val;
                    if (r + 1 < rows) block[(r + 1) * cols + col] = Mul11Table[baseIdx + 1] * val;
                }
                return;
            default:
                throw new InvalidDataException($"Unsupported ACM column filler index {ind}.");
        }
    }

    private static void FillRunLength(ref BitReader bits, int[] block, int col, int cols, int rows, short val, int ind)
    {
        bool twoZeroCode = (ind - 17) % 3 == 0;
        int r = 0;
        while (r < rows)
        {
            if (bits.Read(1) == 0)
            {
                r += twoZeroCode ? 2 : 1;
                continue;
            }
            if (twoZeroCode && bits.Read(1) == 0)
            {
                r++;
                continue;
            }

            int coeff = ind switch
            {
                17 or 18 => bits.Read(1) == 0 ? -1 : 1,
                20 or 21 => K2Values[bits.Read(2)],
                23 or 24 => bits.Read(1) == 0
                    ? (bits.Read(1) == 0 ? -1 : 1)
                    : K3HighValues[bits.Read(2)],
                _ => K4Values[bits.Read(3)]
            };
            block[r * cols + col] = coeff * val;
            r++;
        }
    }

    private static void FillPackedTriples(ref BitReader bits, int[] block, int col, int cols, int rows, short val, int width, int limit, sbyte[] table)
    {
        for (int r = 0; r < rows; r += 3)
        {
            int v = bits.Read(width);
            if (v >= limit) throw new InvalidDataException($"Invalid ACM packed-trit code {v} >= {limit}.");
            int baseIdx = v * 3;
            block[r * cols + col] = table[baseIdx] * val;
            if (r + 1 < rows) block[(r + 1) * cols + col] = table[baseIdx + 1] * val;
            if (r + 2 < rows) block[(r + 2) * cols + col] = table[baseIdx + 2] * val;
        }
    }

    private static void SubbandSynthesis(int[] wrap, int[] block, int levels, int rows, int cols)
    {
        int total = rows * cols;
        for (int k = 0; k < levels; k++)
        {
            int step = 1 << (levels - 1 - k);
            int pairs = (total / step) / 2;
            int wOff = 2 * k;
            int r0 = wrap[wOff], r1 = wrap[wOff + 1];
            int idx = 0;

            for (int p = 0; p < pairs; p++)
            {
                int r2 = block[idx];
                block[idx] = r1 * 2 + (r0 + r2);
                idx += step;

                int r3 = block[idx];
                block[idx] = r2 * 2 - (r1 + r3);
                idx += step;

                r0 = r2;
                r1 = r3;
            }

            wrap[wOff] = r0;
            wrap[wOff + 1] = r1;
        }
    }

    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _pos;
        private ulong _acc;
        private int _avail;

        public BitReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _pos = 0;
            _acc = 0;
            _avail = 0;
        }

        public int Read(int count)
        {
            while (_avail < count)
            {
                byte b = _pos < _data.Length ? _data[_pos++] : (byte)0;
                _acc |= (ulong)b << _avail;
                _avail += 8;
            }
            int result = (int)(_acc & ((1UL << count) - 1));
            _acc >>= count;
            _avail -= count;
            return result;
        }
    }

    private static sbyte[] BuildMul3Table()
    {
        var table = new sbyte[27 * 3];
        int i = 0;
        for (int c = -1; c <= 1; c++)
            for (int b = -1; b <= 1; b++)
                for (int a = -1; a <= 1; a++)
                {
                    table[i++] = (sbyte)a;
                    table[i++] = (sbyte)b;
                    table[i++] = (sbyte)c;
                }
        return table;
    }

    private static sbyte[] BuildMul5Table()
    {
        var table = new sbyte[125 * 3];
        int i = 0;
        for (int c = -2; c <= 2; c++)
            for (int b = -2; b <= 2; b++)
                for (int a = -2; a <= 2; a++)
                {
                    table[i++] = (sbyte)a;
                    table[i++] = (sbyte)b;
                    table[i++] = (sbyte)c;
                }
        return table;
    }

    private static sbyte[] BuildMul11Table()
    {
        var table = new sbyte[121 * 2];
        int i = 0;
        for (int b = -5; b <= 5; b++)
            for (int a = -5; a <= 5; a++)
            {
                table[i++] = (sbyte)a;
                table[i++] = (sbyte)b;
            }
        return table;
    }
}
