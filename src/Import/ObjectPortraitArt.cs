using System;
using System.Buffers.Binary;
using System.IO;

namespace FalloutRemake.Import;

/// <summary>CE loot portrait: the object's rotation and last FRM frame, without changing static inventory-art validation.</summary>
public sealed record ObjectPortraitArt(ResourceIdentity Source, ResourceIdentity Palette, int Direction, int Frame, int Width, int Height, ReadOnlyMemory<byte> Rgba)
{
    public static ObjectPortraitArt Decode(GameResource source, GameResource palette, int direction)
    {
        byte[] bytes = source.Bytes;
        if (bytes.Length is < 74 or > 33554432 || direction is < 0 or > 5) throw new InvalidDataException("Invalid object portrait source/direction.");
        int Word(int at) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at, 4));
        int Half(int at) => BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(at, 2));
        int count = Half(8), offset = Word(34 + direction * 4);
        if (Word(0) != 4 || count is < 1 or > 512 || Word(58) != bytes.Length - 62 || offset < 0 || offset > bytes.Length - 74)
            throw new InvalidDataException("Invalid object portrait FRM header.");
        int at = 62 + offset;
        for (int frame = 0; frame < count; frame++)
        {
            if (at > bytes.Length - 12) throw new InvalidDataException("Truncated object portrait frame.");
            int width = Half(at), height = Half(at + 2), size = Word(at + 4);
            if (width is < 1 or > 2048 || height is < 1 or > 2048 || size != width * height || size > bytes.Length - at - 12)
                throw new InvalidDataException("Invalid object portrait frame bounds.");
            if (frame == count - 1)
                return new(ResourceIdentity.From(source), ResourceIdentity.From(palette), direction, frame, width, height,
                    IndexedPalette.Decode(bytes.AsSpan(at + 12, size), palette.Bytes));
            at += 12 + size;
        }
        throw new InvalidDataException("Missing object portrait frame.");
    }
}
