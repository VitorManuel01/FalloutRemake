using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace FalloutRemake.HrpInterfacePack;

/// <summary>Minimal lossless PNG encoder: straight RGBA8, no palette inference, row filter zero.</summary>
internal static class RgbaPng
{
    public static byte[] Encode(int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (width < 1 || height < 1 || rgba.Length != checked(width * height * 4)) throw new InvalidDataException("Invalid RGBA dimensions.");
        using var result = new MemoryStream();
        result.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; ihdr[9] = 6;
        Chunk(result, "IHDR", ihdr);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            for (int y = 0; y < height; y++) { z.WriteByte(0); z.Write(rgba.Slice(y * width * 4, width * 4)); }
        Chunk(result, "IDAT", compressed.ToArray()); Chunk(result, "IEND", Array.Empty<byte>());
        return result.ToArray();
    }
    private static void Chunk(Stream target, string name, byte[] bytes)
    {
        byte[] type = Encoding.ASCII.GetBytes(name), word = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, bytes.Length); target.Write(word); target.Write(type); target.Write(bytes);
        uint crc = Crc32(type.Concat(bytes).ToArray());
        BinaryPrimitives.WriteUInt32BigEndian(word, crc); target.Write(word);
    }
    public static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xEDB88320u);
        }
        return ~crc;
    }
}
