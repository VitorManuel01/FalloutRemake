using System.Buffers.Binary;

namespace FalloutRemake.HrpInterfacePack;

internal sealed record HrpFrame(int DataOffset, int Width, int Height, int OffsetX, int OffsetY, ReadOnlyMemory<byte> Indices);
internal sealed record HrpDirection(int Index, int Offset, int XShift, int YShift, HrpFrame[] Frames);
internal sealed record HrpFrm(int Version, int Fps, int ActionFrame, int FramesPerDirection, HrpDirection[] Directions)
{
    public static HrpFrm Read(byte[] bytes)
    {
        if (bytes.Length < 74) throw new InvalidDataException("FRM header/frame is truncated.");
        int Word(int at) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at, 4));
        short Half(int at) => BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(at, 2));
        int count = Half(8), size = Word(58);
        if (Word(0) != 4 || count < 1 || count > 1024 || size != bytes.Length - 62 || Half(4) < 0 || Half(6) < 0)
            throw new InvalidDataException("Unsupported or inconsistent FRM v4 header.");
        var directions = new HrpDirection[6];
        for (int d = 0; d < 6; d++)
        {
            int offset = Word(34 + 4 * d), cursor = 62 + offset;
            if (offset < 0 || offset >= size) throw new InvalidDataException("FRM direction is outside the frame area.");
            var frames = new HrpFrame[count];
            for (int f = 0; f < count; f++)
            {
                if (cursor < 62 || cursor > bytes.Length - 12) throw new InvalidDataException("FRM frame header is truncated.");
                int width = Half(cursor), height = Half(cursor + 2), pixels = Word(cursor + 4);
                if (width is < 1 or > 8192 || height is < 1 or > 8192 || pixels != checked(width * height)
                    || pixels > bytes.Length - cursor - 12)
                    throw new InvalidDataException("FRM frame dimensions/pixel payload are inconsistent.");
                frames[f] = new(cursor - 62, width, height, Half(cursor + 8), Half(cursor + 10), bytes.AsMemory(cursor + 12, pixels));
                cursor += 12 + pixels;
            }
            directions[d] = new(d, offset, Half(10 + d * 2), Half(22 + d * 2), frames);
        }
        return new(Word(0), Half(4), Half(6), count, directions);
    }
}
