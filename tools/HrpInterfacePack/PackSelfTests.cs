using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using FalloutRemake.Import;

namespace FalloutRemake.HrpInterfacePack;

internal static class PackSelfTests
{
    public static void Run()
    {
        void Assert(bool valid, string reason) { if (!valid) throw new InvalidDataException(reason); }
        void Refuses(Action action) { try { action(); } catch (InvalidDataException) { return; } throw new InvalidDataException("Malformed resource was accepted."); }
        byte[] source = new byte[94];
        void Word(int at, int value) => BinaryPrimitives.WriteInt32BigEndian(source.AsSpan(at, 4), value);
        void Half(int at, short value) => BinaryPrimitives.WriteInt16BigEndian(source.AsSpan(at, 2), value);
        Word(0, 4); Half(4, 0); Half(6, 0); Half(8, 2); Half(14, -1); Half(26, 5); Word(58, 32);
        foreach (int at in new[] { 62, 78 }) { Half(at, 2); Half(at + 2, 2); Word(at + 4, 4); Half(at + 8, -2); Half(at + 10, 3); }
        new byte[] { 0, 1, 1, 0 }.CopyTo(source, 74); new byte[] { 1, 0, 0, 1 }.CopyTo(source, 90);
        HrpFrm frm = HrpFrm.Read(source);
        Assert(frm.Fps == 0 && frm.FramesPerDirection == 2 && frm.Directions.Length == 6, "Static FPS zero or frame/direction count lost.");
        Assert(frm.Directions[2].XShift == -1 && frm.Directions[2].YShift == 5
            && frm.Directions[0].Frames[0].OffsetX == -2 && frm.Directions[0].Frames[1].OffsetY == 3, "Direction/frame offsets lost.");
        Assert(frm.Directions.Select(d => d.Frames[0].DataOffset).Distinct().Count() == 1, "Aliased directions lost their shared frame address.");
        Refuses(() => HrpFrm.Read(source[..^1]));
        byte[] invalid = source.ToArray(); invalid[3] = 3; Refuses(() => HrpFrm.Read(invalid));
        invalid = source.ToArray(); BinaryPrimitives.WriteInt32BigEndian(invalid.AsSpan(34, 4), 9999); Refuses(() => HrpFrm.Read(invalid));
        invalid = source.ToArray(); BinaryPrimitives.WriteInt32BigEndian(invalid.AsSpan(66, 4), 5); Refuses(() => HrpFrm.Read(invalid));
        Console.WriteLine("PASS HRP FRM static/multiframe aliases, signed offsets and corrupt bounds/version rejection.");
        byte[] palette = new byte[768 + 32768]; palette[3] = 4; palette[4] = 5; palette[5] = 6;
        byte[] rgba = IndexedPalette.Decode(frm.Directions[0].Frames[0].Indices.Span, palette);
        Assert(rgba[3] == 0 && rgba[7] == 255 && rgba[4] == 16 && rgba[5] == 20 && rgba[6] == 24, "Existing palette decode/transparent index zero changed.");
        byte[] png = RgbaPng.Encode(2, 2, rgba);
        Assert(png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "Invalid PNG signature.");
        int cursor = 8, chunks = 0; byte[]? decoded = null;
        while (cursor < png.Length)
        {
            int count = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(cursor, 4)); cursor += 4;
            string type = Encoding.ASCII.GetString(png, cursor, 4);
            Assert(RgbaPng.Crc32(png.AsSpan(cursor, count + 4)) == BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(cursor + count + 4, 4)), "PNG chunk checksum is invalid.");
            if (type == "IHDR") Assert(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(cursor + 4, 4)) == 2
                && BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(cursor + 8, 4)) == 2 && png[cursor + 13] == 6, "PNG geometry/RGBA color type changed.");
            if (type == "IDAT")
            {
                using var compressed = new MemoryStream(png, cursor + 4, count); using var z = new ZLibStream(compressed, CompressionMode.Decompress);
                using var raw = new MemoryStream(); z.CopyTo(raw); decoded = raw.ToArray();
            }
            cursor += count + 8; chunks++;
        }
        Assert(chunks == 3 && decoded != null && decoded.Length == 18 && decoded[0] == 0 && decoded[9] == 0
            && decoded.AsSpan(1, 8).SequenceEqual(rgba.AsSpan(0, 8)) && decoded.AsSpan(10, 8).SequenceEqual(rgba.AsSpan(8, 8)), "PNG did not preserve straight RGBA scanlines.");
        Console.WriteLine("PASS PNG signature, IHDR, every chunk CRC and independent zlib/straight-RGBA roundtrip.");
        Refuses(() => Program.RequireHash("unverified", Program.ArchiveHash, "archive"));
        Program.RequireHash(Program.ArchiveHash.ToUpperInvariant(), Program.ArchiveHash, "archive");
        Console.WriteLine("PASS provenance hash refusal and normalized matching.");
        ClassicPack.ValidateSelection("master.dat", "art/intrface/invbox.frm");
        ClassicPack.ValidateSelection("patch000.dat", "art/intrface/invbox.frm");
        Refuses(() => ClassicPack.ValidateSelection("f2_res.dat", "art/intrface/invbox.frm"));
        Refuses(() => ClassicPack.ValidateSelection("arbitrary-mod.dat", "art/intrface/invbox.frm"));
        Refuses(() => ClassicPack.ValidateSelection("master.dat", "color.pal"));
        Console.WriteLine("PASS explicit vanilla archive/art selection guards; HRP/mod archives cannot be mislabeled vanilla.");
        Console.WriteLine("HRP_PACK_SELF_TEST_OK: 4 groups.");
    }
}
