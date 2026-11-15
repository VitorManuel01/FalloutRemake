using System.Buffers.Binary;
using FalloutRemake.Import;

internal static class ObjectPortraitTests
{
    public static void Run(Action<string, Action> check)
    {
        byte[] Frames()
        {
            var b = new byte[90];
            BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(0), 4); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(8), 2);
            BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(58), 28);
            foreach (int at in new[] { 62, 76 })
            { BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(at), 2); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(at + 2), 1); BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at + 4), 2); }
            b[75] = 1; b[88] = 2; return b;
        }
        GameResource Resource(byte[] b) => new("object.frm", "synthetic", b);
        check("loot portrait uses the requested shared direction and last/open FRM frame with canonical transparent palette", () =>
        {
            var palette = new byte[33536]; palette[6] = 63; palette[7] = 10; palette[8] = 4;
            var source = Frames(); var art = ObjectPortraitArt.Decode(Resource(source), Resource(palette), 5);
            if (art.Direction != 5 || art.Frame != 1 || art.Width != 2 || art.Height != 1
                || !art.Rgba.Span.SequenceEqual(new byte[] { 252, 40, 16, 255, 0, 0, 0, 0 })) throw new Exception("Wrong open-frame pixels.");
            source[88] = 0; palette[6] = 0;
            if (art.Rgba.Span[0] != 252) throw new Exception("Decoded portrait aliases mutable input.");
        });
        check("loot portrait rejects truncated, oversized, invalid frame counts, offsets and pixel bounds", () =>
        {
            var valid = Frames();
            var variants = new List<byte[]> { valid[..^1] };
            foreach (int at in new[] { 0, 8, 34, 58, 62, 80 }) { var bad = valid.ToArray(); bad[at] = 127; variants.Add(bad); }
            foreach (var bad in variants)
            { try { ObjectPortraitArt.Decode(Resource(bad), Resource(new byte[33536]), 0); } catch (InvalidDataException) { continue; } throw new Exception("Corrupt portrait accepted."); }
            try { ObjectPortraitArt.Decode(Resource(valid), Resource(new byte[33536]), 6); } catch (InvalidDataException) { return; }
            throw new Exception("Invalid direction accepted.");
        });
    }
}
