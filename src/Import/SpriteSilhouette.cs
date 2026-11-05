using System;
using System.Buffers.Binary;
using System.IO;

namespace FalloutRemake.Import;

/// <summary>
/// First frame of a static FRM as an opacity silhouette (palette index 0 is transparent): size, the CE placement
/// shift (direction shift plus frame offset) and, per column, the lowest opaque row (-1 for an empty column).
/// </summary>
public sealed record SpriteSilhouette(int Width, int Height, int ShiftX, int ShiftY, int[] Bottom)
{
    const int HeaderBytes = 62, FrameHeader = 12;

    /// <summary>Screen rectangle origin where CE draws this frame for an object on the hex whose center is (hexX, hexY).</summary>
    public (double Left, double Top) Placement(double hexX, double hexY, int offsetX, int offsetY) =>
        (hexX + offsetX + ShiftX - Width / 2, hexY + offsetY + ShiftY - Height + 1);

    public static SpriteSilhouette Decode(GameResource frm, int rotation = 0)
    {
        byte[] b = frm.Bytes;
        if (b.Length < HeaderBytes + FrameHeader || rotation is < 0 or > 5) throw new InvalidDataException("Truncated FRM or invalid rotation.");
        int Word(int offset) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(offset, 4));
        short Half(int offset) => BinaryPrimitives.ReadInt16BigEndian(b.AsSpan(offset, 2));
        // Single-direction art stores only direction 0.
        if (rotation > 0 && Word(34 + rotation * 4) == 0) rotation = 0;
        int frame = HeaderBytes + Word(34 + rotation * 4);
        if (frame < HeaderBytes || frame + FrameHeader > b.Length) throw new InvalidDataException("FRM frame offset outside the file.");
        int width = Half(frame), height = Half(frame + 2);
        if (width <= 0 || height <= 0 || frame + FrameHeader + width * height > b.Length) throw new InvalidDataException("FRM frame outside the file.");
        var bottom = new int[width];
        for (int x = 0; x < width; x++)
        {
            bottom[x] = -1;
            for (int y = height - 1; y >= 0; y--)
                if (b[frame + FrameHeader + y * width + x] != 0) { bottom[x] = y; break; }
        }
        return new SpriteSilhouette(width, height, Half(10 + rotation * 2) + Half(frame + 8), Half(22 + rotation * 2) + Half(frame + 10), bottom);
    }
}
